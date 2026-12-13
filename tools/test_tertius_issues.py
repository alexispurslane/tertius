#!/usr/bin/env python3
"""The planning logic of the Tertius project-management scripts."""

import contextlib
import importlib.util
import io
import json
import unittest
from pathlib import Path
from unittest import mock

ROOT = Path(__file__).parents[1]
SCRIPTS = ROOT / ".agents" / "skills" / "tertius-issues" / "scripts"
FIXTURES = ROOT / "tools" / "fixtures" / "review_comments"


def load(name):
    spec = importlib.util.spec_from_file_location(name, SCRIPTS / f"{name}.py")
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


board_sync = load("board_sync")
review_comments = load("review_comments")


def issue(number, status="Todo", state="OPEN", children=None):
    return {
        "id": f"issue-{number}",
        "url": f"https://github.com/alexispurslane/tertius/issues/{number}",
        "status": status,
        "type": "Issue",
        "number": number,
        "state": state,
        "children": children or [],
    }


def gh_item(number, kind, status):
    """A project item as `gh project item-list --format json` prints it, cut to the fields that board_sync.py reads."""
    path = "issues" if kind == "Issue" else "pull"
    url = f"https://github.com/alexispurslane/tertius/{path}/{number}"
    return {"id": f"{kind}-{number}", "status": status, "content": {"type": kind, "number": number, "url": url}}


class FakeGh:
    """gh over a board of open issues 1 to `issues`, each in Todo, of which `items` are project items.

    Like gh, it lists issues newest first and returns at most the --limit that the call asks for.
    """

    def __init__(self, issues, items):
        self.issues = [{"number": n, "state": "OPEN", "url": f"https://github.com/alexispurslane/tertius/issues/{n}", "subIssues": {"nodes": []}} for n in range(issues, 0, -1)]
        self.items = [gh_item(n, "Issue", "Todo") for n in items]
        self.edits = []

    def close(self, number):
        self.issues[len(self.issues) - number]["state"] = "CLOSED"

    def __call__(self, *args):
        if args[2] == "item-edit":
            self.edits.append(args)
            return ""
        limit = int(args[args.index("--limit") + 1])
        if args[2] == "item-list":
            return json.dumps({"items": self.items[:limit]})
        return json.dumps(self.issues[:limit] if args[1] == "issue" else [])


def audit(gh, *argv):
    """What the audit prints over the fake gh."""
    out = io.StringIO()
    with mock.patch.object(board_sync, "run", gh), contextlib.redirect_stdout(out):
        board_sync.main(list(argv))
    return out.getvalue()


class BoardSyncTests(unittest.TestCase):
    def test_a_draft_pull_request_moves_its_issue_and_pr_to_in_progress(self):
        items = [issue(9, status="Todo"), issue(10, status="In Review", state="OPEN")]
        items[1]["type"] = "PullRequest"
        items[1]["url"] = "https://github.com/alexispurslane/tertius/pull/10"
        prs = [{"number": 10, "state": "OPEN", "isDraft": True, "url": items[1]["url"], "closingIssuesReferences": [{"number": 9, "url": items[0]["url"]}]}]

        changes = board_sync.plan(items, prs)

        self.assertEqual([(change["url"], change["to"]) for change in changes], [
            (items[0]["url"], "In Progress"),
            (items[1]["url"], "In Progress"),
        ])

    def test_a_ready_pull_request_moves_to_in_review(self):
        items = [issue(9), issue(10, state="OPEN")]
        items[1]["type"] = "PullRequest"
        items[1]["url"] = "https://github.com/alexispurslane/tertius/pull/10"
        prs = [{"number": 10, "state": "OPEN", "isDraft": False, "url": items[1]["url"], "closingIssuesReferences": [{"number": 9, "url": items[0]["url"]}]}]

        changes = board_sync.plan(items, prs)

        self.assertEqual([(change["url"], change["to"]) for change in changes], [
            (items[0]["url"], "In Review"),
            (items[1]["url"], "In Review"),
        ])

    def test_an_issue_without_an_active_pull_request_stays_todo_or_backlog(self):
        items = [issue(1, status="Todo"), issue(2, status="Backlog")]

        self.assertEqual(board_sync.plan(items, []), [])

    def test_an_epic_follows_its_native_sub_issues(self):
        parent = issue(1, status="Todo", children=[2, 3])
        child_active = issue(2, status="In Progress")
        child_done = issue(3, status="Done", state="CLOSED")
        parent["children"] = [child_active, child_done]

        changes = board_sync.plan([parent, child_active, child_done], [])

        self.assertEqual([(change["url"], change["to"]) for change in changes], [(parent["url"], "In Progress")])
        child_active["state"] = "CLOSED"
        child_active["status"] = "Done"
        self.assertEqual([(change["url"], change["to"]) for change in board_sync.plan([parent, child_active, child_done], [])], [
            (parent["url"], "Done")
        ])

    def test_a_merged_pull_request_closes_the_issue_and_marks_done(self):
        items = [issue(9, status="In Review", state="CLOSED"), issue(10, status="In Review", state="MERGED")]
        items[1]["type"] = "PullRequest"
        items[1]["url"] = "https://github.com/alexispurslane/tertius/pull/10"
        prs = [{"number": 10, "state": "MERGED", "isDraft": False, "url": items[1]["url"], "closingIssuesReferences": [{"number": 9, "url": items[0]["url"]}]}]

        changes = board_sync.plan(items, prs)

        self.assertEqual([(change["url"], change["to"]) for change in changes], [
            (items[0]["url"], "Done"),
            (items[1]["url"], "Done"),
        ])

    def test_a_reopened_issue_whose_pull_requests_merged_leaves_done(self):
        # #321: #235 was reopened after its merged #313 was reverted, and the audit planned it from In Progress to Done.
        items = [issue(9, status="In Progress"), issue(10, status="Done"), issue(11, status="Done", state="MERGED")]
        items[2]["type"] = "PullRequest"
        items[2]["url"] = "https://github.com/alexispurslane/tertius/pull/11"
        closes = [{"number": n, "url": items[n - 9]["url"]} for n in (9, 10)]
        prs = [{"number": 11, "state": "MERGED", "isDraft": False, "url": items[2]["url"], "closingIssuesReferences": closes}]

        changes = board_sync.plan(items, prs)

        self.assertEqual([(change["url"], change["to"]) for change in changes], [(items[1]["url"], "Todo")])

    def test_an_issue_whose_pull_request_just_merged_keeps_its_column_until_github_closes_it(self):
        # Review of #322: the audit runs right after a merge, before GitHub closes the issue, and moved it back to Todo.
        items = [issue(5, status="In Review")]
        prs = [{"number": 6, "state": "MERGED", "isDraft": False, "url": "https://github.com/alexispurslane/tertius/pull/6", "closingIssuesReferences": [{"number": 5, "url": items[0]["url"]}]}]

        self.assertEqual(board_sync.plan(items, prs), [])

    def test_a_reopened_issue_whose_newest_pull_request_closed_unmerged_returns_to_todo(self):
        # Review of #322: the earlier merged pull request decided, so the newer closed one never sent the issue to Todo.
        items = [issue(7, status="In Progress")]
        closes = [{"number": 7, "url": items[0]["url"]}]
        merged = {"number": 1, "state": "MERGED", "isDraft": False, "url": "https://github.com/alexispurslane/tertius/pull/1", "closingIssuesReferences": closes}
        closed = {"number": 2, "state": "CLOSED", "isDraft": True, "url": "https://github.com/alexispurslane/tertius/pull/2", "closingIssuesReferences": closes}

        changes = board_sync.plan(items, [closed, merged])

        self.assertEqual([(change["url"], change["to"]) for change in changes], [(items[0]["url"], "Todo")])

    def test_a_closed_unmerged_pull_request_is_done_and_its_open_issue_returns_to_todo(self):
        # #317: once the audit read the whole board, it planned the closed drafts #207, #211 and #233 from Done back to
        # Todo, because the items from gh carried a state only for issues.
        items = [gh_item(9, "Issue", "In Progress"), gh_item(10, "PullRequest", "In Progress")]
        issues = [{"number": 9, "state": "OPEN", "url": items[0]["content"]["url"]}]
        prs = [{"number": 10, "state": "CLOSED", "isDraft": True, "url": items[1]["content"]["url"], "closingIssuesReferences": [{"number": 9, "url": issues[0]["url"]}]}]

        changes = board_sync.plan(board_sync.assemble(items, issues, prs), prs)

        self.assertEqual([(change["url"], change["to"]) for change in changes], [
            (issues[0]["url"], "Todo"),
            (prs[0]["url"], "Done"),
        ])

    def test_an_open_pull_request_decides_its_issue_over_an_older_closed_one(self):
        # #317: gh lists the newest pull request first, and the oldest one that closes an issue decided its status.
        items = [issue(9, status="Todo")]
        old = {"number": 10, "state": "CLOSED", "isDraft": True, "url": "https://github.com/alexispurslane/tertius/pull/10", "closingIssuesReferences": [{"number": 9, "url": items[0]["url"]}]}
        new = {"number": 11, "state": "OPEN", "isDraft": True, "url": "https://github.com/alexispurslane/tertius/pull/11", "closingIssuesReferences": [{"number": 9, "url": items[0]["url"]}]}

        changes = board_sync.plan(items, [new, old])

        self.assertEqual([(change["url"], change["to"]) for change in changes], [(items[0]["url"], "In Progress")])

    def test_an_item_from_another_repository_keeps_its_status(self):
        # Review of #318: a pull request of another repository took the state of the tertius pull request with its number.
        items = [gh_item(10, "PullRequest", "In Progress")]
        items[0]["content"]["url"] = "https://github.com/example/other/pull/10"
        prs = [{"number": 10, "state": "CLOSED", "isDraft": True, "url": "https://github.com/alexispurslane/tertius/pull/10", "closingIssuesReferences": []}]

        self.assertEqual(board_sync.plan(board_sync.assemble(items, [], prs), prs), [])

    def test_the_audit_plans_an_item_that_only_a_list_past_200_holds(self):
        # #317: gh gave the 200 newest of 205 issues, so the audit never saw issue #1.
        gh = FakeGh(issues=205, items=range(1, 206))
        gh.close(1)

        printed = audit(gh)

        self.assertIn("https://github.com/alexispurslane/tertius/issues/1: Todo -> Done", printed)

    def test_the_audit_stops_on_a_list_as_long_as_the_cap_and_plans_nothing(self):
        gh = FakeGh(issues=board_sync.LIMIT + 1, items=[1])
        gh.close(1)

        with self.assertRaises(SystemExit) as stop:
            audit(gh)

        self.assertIn("issues", str(stop.exception))
        self.assertEqual(gh.edits, [])

    def test_a_list_that_reaches_the_cap_stops_the_audit_because_gh_may_have_cut_it(self):
        # #317: gh cut the issue list at 200 of 205, and the audit crashed on issue #1. It also skipped 113 of 313
        # project items without a word. A list as long as the cap may be cut, so the audit plans nothing on it.
        with self.assertRaises(SystemExit) as stop:
            board_sync.complete([{"number": n} for n in range(board_sync.LIMIT)], "issues")
        self.assertIn("issues", str(stop.exception))

    def test_a_list_below_the_cap_is_whole(self):
        entries = [{"number": n} for n in range(board_sync.LIMIT - 1)]

        self.assertEqual(board_sync.complete(entries, "issues"), entries)


def recorded(name):
    """What `gh api repos/alexispurslane/tertius/pulls/<n>/comments` printed on 2026-11-30 with gh 2.105.0.

    The recording is cut: each comment keeps only the fields that review_comments.py reads (path, line,
    original_line, body), and each body keeps its first 60 characters. The JSON form between and around the
    comments is as gh printed it, without a final newline.
    """
    return (FIXTURES / name).read_text()


class ReviewCommentTests(unittest.TestCase):
    def test_the_reader_gives_the_comments_of_one_page(self):
        # `gh api ".../pulls/110/comments?per_page=5&page=1"`: the first page of pull request #110.
        comments = review_comments.paged_items(recorded("pr110-per-page-5-page-1.txt"))

        self.assertEqual(len(comments), 5)
        self.assertEqual(comments[0]["path"], "src/Tertius.Simulation/Internal/Rendering/RenderSnapshotBuilder.cs")
        self.assertEqual(comments[0]["original_line"], 119)

    def test_the_reader_gives_the_comments_of_two_pages(self):
        # `gh api ".../pulls/110/comments?per_page=5" --paginate` made two requests (5 and 3 comments).
        # gh 2.105.0 printed both pages as one array.
        comments = review_comments.paged_items(recorded("pr110-per-page-5-paginated.txt"))

        first, second = (json.loads(recorded(f"pr110-per-page-5-page-{page}.txt")) for page in (1, 2))
        self.assertEqual(comments, first + second)

    def test_the_reader_joins_pages_that_arrive_as_separate_arrays(self):
        first, second = (recorded(f"pr110-per-page-5-page-{page}.txt") for page in (1, 2))

        for between in ("", "\n", "\n\n", "\n \n"):
            with self.subTest(between=between):
                comments = review_comments.paged_items(first + between + second + "\n")
                self.assertEqual(comments, json.loads(first) + json.loads(second))

    def test_the_reader_gives_no_comment_for_a_pull_request_without_inline_comments(self):
        # Pull request #108 has no inline comment. gh printed "[]".
        self.assertEqual(review_comments.paged_items(recorded("pr108-paginated.txt")), [])
        self.assertEqual(review_comments.paged_items(""), [])
        self.assertEqual(review_comments.paged_items("\n"), [])

    def test_the_reader_skips_space_before_the_first_page(self):
        page = recorded("pr110-per-page-5-page-1.txt")

        self.assertEqual(review_comments.paged_items("\n" + page), json.loads(page))

    def test_a_finding_that_is_already_a_comment_is_not_posted_again(self):
        # A later push moved this comment from line 521 to line 527. A finding on the head's diff names line 527.
        existing = review_comments.paged_items(recorded("pr98-paginated.txt"))
        current = existing[2]
        self.assertEqual((current["line"], current["original_line"]), (527, 521))
        finding = {"path": current["path"], "line": 527, "body": current["body"]}

        self.assertEqual(review_comments.new_findings([finding], existing), [])

    def test_a_finding_whose_comment_a_push_moved_is_not_posted_again(self):
        # The finding was posted at line 521. A later push moved its comment to line 527.
        existing = review_comments.paged_items(recorded("pr98-paginated.txt"))
        moved = existing[2]
        self.assertEqual((moved["line"], moved["original_line"]), (527, 521))
        finding = {"path": moved["path"], "line": 521, "body": moved["body"]}

        self.assertEqual(review_comments.new_findings([finding], existing), [])

    def test_a_finding_whose_comment_is_outdated_is_not_posted_again(self):
        # A later push made this comment outdated: GitHub gives it "line": null and keeps "original_line".
        existing = review_comments.paged_items(recorded("pr98-paginated.txt"))
        outdated = existing[0]
        self.assertIsNone(outdated["line"])
        finding = {"path": outdated["path"], "line": outdated["original_line"], "body": outdated["body"]}

        self.assertEqual(review_comments.new_findings([finding], existing), [])

    def test_a_finding_that_is_not_a_comment_yet_is_posted(self):
        existing = review_comments.paged_items(recorded("pr98-paginated.txt"))
        finding = {"path": "src/Tertius.Rendering/Scene/PreparedScene.cs", "line": 313, "body": "A new finding."}

        self.assertEqual(review_comments.new_findings([finding], existing), [finding])

    def test_the_reply_uses_the_github_in_reply_to_parameter(self):
        self.assertEqual(review_comments.reply_arguments(100, "done"), ["-F", "in_reply_to=100", "-f", "body=done"])

    def test_the_review_thread_is_found_by_its_comment_database_id(self):
        threads = [
            {"id": "thread-1", "comments": {"nodes": [{"databaseId": 100}]}}
        ]

        self.assertEqual(review_comments.thread_id_for_comment(threads, 100), "thread-1")
        with self.assertRaisesRegex(ValueError, "comment 999"):
            review_comments.thread_id_for_comment(threads, 999)


if __name__ == "__main__":
    unittest.main()
