#!/usr/bin/env python3
"""Tool code. The tests of tools/dev-shell-hooks.sh, which the dev shell runs at its start to point git at the
repository's hooks (.githooks/).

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
ENV = {
    **os.environ,
    "GIT_CONFIG_GLOBAL": os.devnull,
    "GIT_CONFIG_SYSTEM": os.devnull,
    "GIT_CONFIG_NOSYSTEM": "1",
}
HOOKS = "core.hooksPath"
OFF = "/dev/null"


def git(where, *args, check=True):
    return subprocess.run(["git", "-C", str(where), *args], env=ENV, check=check, capture_output=True, text=True)


def start_dev_shell(where):
    """What the dev shell does at its start with the current directory `where`."""
    return subprocess.run(["bash", str(SCRIPT)], cwd=where, env=ENV, capture_output=True, text=True)


def hooks_of(where):
    """The hooks path that git uses in the checkout `where`, or None when no file sets one."""
    found = git(where, "config", "--get", HOOKS, check=False)
    return found.stdout.strip() if found.returncode == 0 else None


def shared_hooks_of(where):
    """The hooks path in the configuration file that every worktree of the repository reads, or None."""
    common = Path(git(where, "rev-parse", "--path-format=absolute", "--git-common-dir").stdout.strip())
    found = git(where, "config", "--file", str(common / "config"), "--get", HOOKS, check=False)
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

    def test_a_dev_shell_in_one_worktree_leaves_another_worktrees_hooks_off(self):
        git(self.research, "config", "--worktree", HOOKS, OFF)

        start_dev_shell(self.build)

        self.assertEqual(hooks_of(self.research), OFF)
        self.assertEqual(hooks_of(self.build), ".githooks")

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


class TheDevShell(unittest.TestCase):
    def test_sets_the_hooks_path_only_through_the_script(self):
        flake = Path(__file__).parent.with_name("flake.nix").read_text()

        self.assertIn("bash ${./tools/dev-shell-hooks.sh}", flake)
        self.assertNotIn("git config", flake)


class OutsideARepository(unittest.TestCase):
    def test_the_dev_shell_starts_without_an_error_and_writes_nothing(self):
        folder = Path(tempfile.mkdtemp(prefix="tertius-dev-shell-hooks-", dir=SCRATCH))
        self.addCleanup(shutil.rmtree, folder, ignore_errors=True)

        shell = start_dev_shell(folder)

        self.assertEqual(shell.returncode, 0, shell.stderr)
        self.assertEqual(shell.stdout + shell.stderr, "")
        self.assertEqual(list(folder.iterdir()), [])


if __name__ == "__main__":
    unittest.main()
