#!/usr/bin/env python3
"""Tool code. The tests of tools/dev-shell-hooks.sh, which the dev shell runs at its start to point git at the
repository's hooks (.githooks/), and of the flake's shell hook, which finds that script in the checkout (#113).

    nix develop --command python3 -I tools/test_dev_shell_hooks.py

The standard library and git only. Each test builds its own repository in a fresh folder and reads no configuration of
the user or of the system, so the user's own hooks path cannot change a result.
"""

import os
import shutil
import subprocess
import tempfile
import unittest
from pathlib import Path

SCRIPT = Path(__file__).with_name("dev-shell-hooks.sh")
SCRATCH = "/private/tmp" if os.path.isdir("/private/tmp") else None
# A hook or a wrapper that runs these tests sets these. They would point git, and the script under test, at the
# repository of this checkout or would give git a hooks path of their own.
GIT_OUTSIDE = ("GIT_DIR", "GIT_INDEX_FILE", "GIT_WORK_TREE", "GIT_PREFIX", "GIT_COMMON_DIR", "GIT_CONFIG_PARAMETERS",
               "GIT_CONFIG_COUNT")
ENV = {
    **{key: value for key, value in os.environ.items() if key not in GIT_OUTSIDE},
    "GIT_CONFIG_GLOBAL": os.devnull,
    "GIT_CONFIG_SYSTEM": os.devnull,
    "GIT_CONFIG_NOSYSTEM": "1",
}
HOOKS = "core.hooksPath"
OFF = "/dev/null"


def git(where, *args, check=True):
    return subprocess.run(["git", "-C", str(where), *args], env=ENV, check=check, capture_output=True, text=True)


def start_dev_shell(where, env=ENV):
    """What the dev shell does at its start with the current directory `where`."""
    return subprocess.run(["bash", str(SCRIPT)], cwd=where, env=env, capture_output=True, text=True)


def common_folder(where):
    """The git folder that every worktree of the repository shares."""
    return Path(git(where, "rev-parse", "--path-format=absolute", "--git-common-dir").stdout.strip())


def own_hooks_of(where):
    """The hooks path in the configuration file of the worktree `where` alone, or None."""
    found = git(where, "config", "--worktree", "--get", HOOKS, check=False)
    return found.stdout.strip() if found.returncode == 0 else None


def hooks_of(where):
    """The hooks path that git uses in the checkout `where`, or None when no file sets one."""
    found = git(where, "config", "--get", HOOKS, check=False)
    return found.stdout.strip() if found.returncode == 0 else None


def shared_hooks_of(where):
    """The hooks path in the configuration file that every worktree of the repository reads, or None."""
    found = git(where, "config", "--file", str(common_folder(where) / "config"), "--get", HOOKS, check=False)
    return found.stdout.strip() if found.returncode == 0 else None


class Repository(unittest.TestCase):
    """A repository with one commit, and a way to add linked worktrees to it."""

    def setUp(self):
        self.folder = Path(tempfile.mkdtemp(prefix="tertius-dev-shell-hooks-", dir=SCRATCH))
        self.addCleanup(shutil.rmtree, self.folder, ignore_errors=True)
        self.main = self.folder / "main"
        self.main.mkdir()
        git(self.main, "init", "-q", "-b", "main")
        git(self.main, "config", "user.name", "Hook tests")
        git(self.main, "config", "user.email", "hooks@example.invalid")
        git(self.main, "commit", "-q", "--allow-empty", "-m", "base")

    def worktree(self, name):
        path = self.folder / name
        git(self.main, "worktree", "add", "-q", "-b", name, str(path))
        return path

    def give_each_worktree_its_own_configuration(self):
        git(self.main, "config", "extensions.worktreeConfig", "true")


class AFreshClone(Repository):
    def test_gets_the_repositorys_hooks_at_the_first_start_of_the_dev_shell(self):
        self.assertIsNone(hooks_of(self.main))

        shell = start_dev_shell(self.main)

        self.assertEqual(shell.returncode, 0, shell.stderr)
        self.assertEqual(hooks_of(self.main), ".githooks")

    def test_keeps_hooks_that_it_turned_off(self):
        git(self.main, "config", HOOKS, OFF)

        start_dev_shell(self.main)

        self.assertEqual(hooks_of(self.main), OFF)


class WorktreesWithTheirOwnConfiguration(Repository):
    """The Tertius repository's state: extensions.worktreeConfig is on, and the shared file holds the hooks folder."""

    def setUp(self):
        super().setUp()
        self.give_each_worktree_its_own_configuration()
        git(self.main, "config", HOOKS, ".githooks")
        self.research = self.worktree("research")
        self.build = self.worktree("build")

    def test_a_dev_shell_in_one_worktree_changes_nothing_that_another_worktree_reads(self):
        git(self.main, "config", HOOKS, OFF)
        self.assertIsNone(own_hooks_of(self.research))

        start_dev_shell(self.build)

        self.assertEqual(shared_hooks_of(self.research), OFF)
        self.assertIsNone(own_hooks_of(self.research))
        self.assertEqual(hooks_of(self.research), OFF)

    def test_a_worktree_that_turned_its_hooks_off_keeps_them_off_in_its_own_dev_shell(self):
        git(self.research, "config", "--worktree", HOOKS, OFF)

        start_dev_shell(self.research)

        self.assertEqual(hooks_of(self.research), OFF)

    def test_a_build_checkout_keeps_its_hooks_when_the_shared_value_turns_them_off(self):
        start_dev_shell(self.build)

        git(self.research, "config", HOOKS, OFF)

        self.assertEqual(shared_hooks_of(self.build), OFF)
        self.assertEqual(hooks_of(self.build), ".githooks")

    def test_a_dev_shell_does_not_turn_the_shared_value_back_on(self):
        git(self.main, "config", HOOKS, OFF)

        start_dev_shell(self.build)

        self.assertEqual(shared_hooks_of(self.build), OFF)
        self.assertEqual(hooks_of(self.research), OFF)
        self.assertEqual(hooks_of(self.build), ".githooks")

    def test_the_main_checkout_gets_its_own_value_too(self):
        start_dev_shell(self.main)
        git(self.research, "config", HOOKS, OFF)

        self.assertEqual(hooks_of(self.main), ".githooks")

    def test_a_dev_shell_that_cannot_write_its_worktrees_value_fails_and_leaves_the_shared_value_alone(self):
        git(self.main, "config", "--unset", HOOKS)
        lock = common_folder(self.build) / "worktrees" / "build" / "config.worktree.lock"
        lock.touch()

        shell = start_dev_shell(self.build)

        self.assertNotEqual(shell.returncode, 0)
        self.assertNotEqual(shell.stderr, "")
        self.assertIsNone(shared_hooks_of(self.build))
        self.assertIsNone(hooks_of(self.research))

    def test_a_dev_shell_in_a_subfolder_sets_its_worktree(self):
        below = self.build / "src" / "deep"
        below.mkdir(parents=True)
        git(self.main, "config", HOOKS, OFF)

        start_dev_shell(below)

        self.assertEqual(hooks_of(self.build), ".githooks")


class WorktreesThatShareOneConfiguration(Repository):
    """A repository with linked worktrees and without extensions.worktreeConfig: one file holds the only value."""

    def setUp(self):
        super().setUp()
        self.other = self.worktree("other")

    def test_the_dev_shell_sets_the_shared_value_when_none_is_set(self):
        shell = start_dev_shell(self.other)

        self.assertEqual(shell.returncode, 0, shell.stderr)
        self.assertEqual(hooks_of(self.main), ".githooks")

    def test_the_dev_shell_keeps_a_shared_value_that_is_set(self):
        git(self.main, "config", HOOKS, OFF)

        start_dev_shell(self.other)

        self.assertEqual(hooks_of(self.main), OFF)

    def test_a_hooks_path_of_the_users_own_configuration_does_not_stand_in_for_the_repositorys(self):
        users = self.folder / "users-gitconfig"
        users.write_text("[core]\n\thooksPath = /users/own/hooks\n")

        start_dev_shell(self.other, env={**ENV, "GIT_CONFIG_GLOBAL": str(users)})

        self.assertEqual(shared_hooks_of(self.main), ".githooks")


def run_shell_hook(where, after="", errexit=False):
    """Run the dev shell's shell hook, as `nix develop` evaluated it from flake.nix, with the current directory `where`.
    `nix develop` exports the hook's text as the variable shellHook, so the test runs the flake's own lines, not a copy.
    A VK_ICD_FILENAMES that is set keeps the Linux part of the hook (native/host-nvidia-vulkan.sh) from acting. `after`
    runs in the same shell after the hook, as the user's commands do. `errexit` runs it under `set -e`, as a script that
    sources the dev environment with strict mode (nix print-dev-env, direnv's strict_env) does."""
    hook = os.environ.get("shellHook")
    if hook is None:
        if os.environ.get("IN_NIX_SHELL"):
            raise AssertionError("the dev shell exports no shellHook, so the test cannot read the flake's shell hook")
        raise unittest.SkipTest("run inside `nix develop`, which exports the flake's shell hook as shellHook")
    env = {**ENV, "VK_ICD_FILENAMES": ENV.get("VK_ICD_FILENAMES", os.devnull)}
    return subprocess.run(["bash", *(["-e"] if errexit else []), "-c", hook + "\n" + after], cwd=where, env=env, capture_output=True, text=True)


class TheDevShell(unittest.TestCase):
    def test_sets_the_hooks_path_only_through_the_script_of_its_checkout(self):
        flake = Path(__file__).parent.with_name("flake.nix").read_text()

        self.assertTrue('"$hooks_root/tools/dev-shell-hooks.sh"' in flake, "flake.nix does not run its checkout's script")
        self.assertNotIn("git config", flake)


class TheShellHook(Repository):
    """The flake's shell hook finds the script in the checkout that the shell starts in (#113)."""

    def setUp(self):
        super().setUp()
        self.give_each_worktree_its_own_configuration()
        git(self.main, "config", HOOKS, OFF)
        self.research = self.worktree("research")
        self.build = self.worktree("build")

    def give_script(self, tree, text=None):
        (tree / "tools").mkdir()
        target = tree / "tools" / "dev-shell-hooks.sh"
        if text is None:
            shutil.copy(SCRIPT, target)
        else:
            target.write_text(text)

    def test_started_in_a_subfolder_of_a_worktree_sets_that_worktrees_hooks_path(self):
        self.give_script(self.build)
        below = self.build / "src" / "deep"
        below.mkdir(parents=True)

        shell = run_shell_hook(below)

        self.assertEqual(shell.returncode, 0, shell.stderr)
        self.assertEqual(own_hooks_of(self.build), ".githooks")
        self.assertIsNone(own_hooks_of(self.research))
        self.assertEqual(shared_hooks_of(self.build), OFF)

    def test_leaves_no_variable_of_its_own_in_the_shell(self):
        self.give_script(self.build)

        shell = run_shell_hook(self.build, after='echo "${hooks_root-unset}"')

        self.assertEqual(shell.stdout, "unset\n")

    def test_in_a_tree_without_the_script_does_nothing_and_prints_nothing(self):
        shell = run_shell_hook(self.build)

        self.assertEqual(shell.returncode, 0, shell.stderr)
        self.assertEqual(shell.stdout + shell.stderr, "")
        self.assertIsNone(own_hooks_of(self.build))

    def test_says_so_when_the_script_fails_and_the_shell_still_starts(self):
        self.give_script(self.build, "exit 1\n")

        shell = run_shell_hook(self.build)

        self.assertEqual(shell.returncode, 0, shell.stderr)
        self.assertIn("tools/dev-shell-hooks.sh failed, so the git hooks path is unchanged", shell.stderr)
        self.assertIsNone(own_hooks_of(self.build))


class OutsideARepository(unittest.TestCase):
    def setUp(self):
        self.folder = Path(tempfile.mkdtemp(prefix="tertius-dev-shell-hooks-", dir=SCRATCH))
        self.addCleanup(shutil.rmtree, self.folder, ignore_errors=True)

    def test_the_dev_shell_starts_without_an_error_and_writes_nothing(self):
        shell = start_dev_shell(self.folder)

        self.assertEqual(shell.returncode, 0, shell.stderr)
        self.assertEqual(shell.stdout + shell.stderr, "")
        self.assertEqual(list(self.folder.iterdir()), [])

    def test_the_shell_hook_does_nothing_and_prints_nothing(self):
        shell = run_shell_hook(self.folder)

        self.assertEqual(shell.returncode, 0, shell.stderr)
        self.assertEqual(shell.stdout + shell.stderr, "")
        self.assertEqual(list(self.folder.iterdir()), [])

    def test_the_shell_hook_under_strict_mode_lets_the_shell_go_on(self):
        shell = run_shell_hook(self.folder, after="echo started", errexit=True)

        self.assertEqual((shell.returncode, shell.stdout), (0, "started\n"), shell.stderr)


if __name__ == "__main__":
    unittest.main()
