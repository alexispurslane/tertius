#!/usr/bin/env python3
"""Reconcile Tertius project items with the actual issue, sub-issue and pull-request state."""

import argparse
import json
import subprocess

OWNER = "alexispurslane"
REPO = "alexispurslane/tertius"
PROJECT = 5
# The most entries that one gh list call returns. gh cuts a longer list without a sign, so a list as long as this
# may be cut. On 2026-12-13 the board had 313 items, 205 issues and 111 pull requests (#317).
LIMIT = 10000


def complete(entries, what):
    """The entries of one gh list, which must be shorter than LIMIT: the audit plans nothing on a list gh may have cut."""
    if len(entries) >= LIMIT:
        raise SystemExit(f"gh returned {len(entries)} {what}, its limit, so the list may be cut. Raise LIMIT in board_sync.py.")
    return entries


def decides(pr):
    """Which pull request decides the status of an issue that several of them close: an open one, which is the active
    work, and otherwise the newest, which holds the latest outcome. The largest key decides, so the order of gh's list
    decides nothing."""
    return pr["state"] == "OPEN", pr["number"]


def plan(items, pull_requests):
    """The status changes needed for the current project items."""
    by_url = {pr["url"]: pr for pr in pull_requests}
    for pr in pull_requests:
        for reference in pr.get("closingIssuesReferences", []):
            current = by_url.get(reference["url"])
            if current is None or decides(pr) > decides(current):
                by_url[reference["url"]] = pr
    changes = []
    for item in items:
        expected = expected_status(item, by_url.get(item["url"]))
        if item.get("status") != expected:
            changes.append({"id": item["id"], "url": item["url"], "from": item.get("status"), "to": expected})
    return changes


def assemble(items, issues, pull_requests):
    """The project items of this repository's issues and pull requests, each with the url, state and sub-issues that plan
    reads. The project can hold items of other repositories, which the lists of this repository do not hold, so the
    audit leaves them out. A url names one issue or pull request in every repository, and a number does not."""
    issues_by_url = {issue["url"]: issue for issue in issues}
    pull_requests_by_url = {pr["url"]: pr for pr in pull_requests}
    status_by_url = {item.get("content", {}).get("url"): item.get("status") for item in items}
    assembled = []
    for item in items:
        url = item.get("content", {}).get("url")
        if url in pull_requests_by_url:
            assembled.append(item | {"url": url, "state": pull_requests_by_url[url]["state"]})
        elif url in issues_by_url:
            issue = issues_by_url[url]
            children = [{"state": child["state"], "status": status_by_url.get(child["url"])} for child in issue.get("subIssues", {}).get("nodes", [])]
            assembled.append(item | {"url": url, "state": issue["state"], "children": children})
    return assembled


def expected_status(item, pull_request):
    # The item's own state decides Done: a closed issue, and a merged or closed pull request.
    if item.get("state") in {"CLOSED", "MERGED"}:
        return "Done"
    if pull_request and pull_request["state"] == "OPEN":
        return "In Progress" if pull_request["isDraft"] else "In Review"
    if pull_request and pull_request["state"] == "CLOSED":
        return "Todo"
    if pull_request and pull_request["state"] == "MERGED":
        # An open issue whose deciding pull request merged: GitHub has not closed it yet, or someone reopened it (#321).
        # It keeps its column, except that a reopened issue cannot stay in Done.
        return "Todo" if item.get("status") in {None, "Done"} else item["status"]
    children = item.get("children", [])
    if children:
        if all(child["state"] == "CLOSED" for child in children):
            return "Done"
        if any(child.get("status") in {"In Progress", "In Review"} for child in children):
            return "In Progress"
    if item.get("status") == "Backlog":
        return "Backlog"
    return "In Progress" if item.get("status") == "In Progress" else "Todo"


def run(*args):
    return subprocess.run(args, check=True, capture_output=True, text=True).stdout


def main(argv=None):
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--apply", action="store_true", help="Apply the changes. The default only prints them.")
    args = parser.parse_args(argv)
    limit = str(LIMIT)
    items = complete(json.loads(run("gh", "project", "item-list", str(PROJECT), "--owner", OWNER, "--limit", limit, "--format", "json"))["items"], "project items")
    issues = complete(json.loads(run("gh", "issue", "list", "--repo", REPO, "--state", "all", "--limit", limit, "--json", "number,state,parent,subIssues,url")), "issues")
    pull_requests = complete(json.loads(run("gh", "pr", "list", "--repo", REPO, "--state", "all", "--limit", limit, "--json", "number,state,isDraft,url,closingIssuesReferences")), "pull requests")
    changes = plan(assemble(items, issues, pull_requests), pull_requests)
    if not changes:
        print("Board is current.")
        return
    for change in changes:
        print(f'{change["url"]}: {change["from"]} -> {change["to"]}')
        if args.apply:
            run("gh", "project", "item-edit", str(PROJECT), "--owner", OWNER, "--url", change["url"], "--field", "Status", "--value", change["to"])


if __name__ == "__main__":
    main()
