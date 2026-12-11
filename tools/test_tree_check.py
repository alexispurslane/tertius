#!/usr/bin/env python3
"""Tool code. The tests of the tree that a tool builds and times or tests (#62): tools/demo-timing.sh names the tree's
path and commit in its terminal output and in gpu-timings.json, marks uncommitted changes, and fails when the caller
stands in a nested copy of the repository that git does not own. tools/gpu-trace.sh, tools/test-all.sh and the command
mode of tools/demo-publish.sh fail there too.

    nix develop --command python3 -I tools/test_tree_check.py

The standard library and git only. Each test builds a small git repository in a fresh folder with a copy of the tools
that it runs, and stands in a `dotnet`, a demo and the GPU lock's folders of its own, so no test builds, renders or
touches the real GPU lock.
"""

import json
import os
import shutil
import subprocess
import tempfile
import unittest
from pathlib import Path

TOOLS = Path(__file__).resolve().parent
# The tools that the scripts under test source or run from their own folder.
COPIED = ["demo-timing.sh", "demo-publish.sh", "gpu-trace.sh", "test-all.sh", "tree.sh", "gpu-lock.sh", "gpu-clock.sh", "gpu_clock.py"]
SPAN = "GPU frame span: mean 10.000 ms"


class Repository:
    """A git repository at `root` with the tools under test, a demo stand-in and one commit."""

    def __init__(self, folder: Path):
        self.root = folder / "repo"
        (self.root / "tools").mkdir(parents=True)
        for name in COPIED:
            if (TOOLS / name).exists():
                shutil.copy(TOOLS / name, self.root / "tools" / name)
        self.commands = folder / "commands"
        self.commands.mkdir()
        dotnet = self.commands / "dotnet"
        dotnet.write_text("#!/usr/bin/env bash\nexit 0\n")
        dotnet.chmod(0o755)
        self.env = {
            **os.environ,
            "PATH": f"{self.commands}{os.pathsep}{os.environ['PATH']}",
            "GPU_CALIBRATION_BIN": str(folder / "no-gpu-clock"),
            "TERTIUS_GPU_LOCK": str(folder / "gpu.lock"),
            "TERTIUS_GPU_QUEUE": str(folder / "gpu.queue"),
            "GIT_AUTHOR_NAME": "test", "GIT_AUTHOR_EMAIL": "test@example.invalid",
            "GIT_COMMITTER_NAME": "test", "GIT_COMMITTER_EMAIL": "test@example.invalid",
        }
        self.add_tree(self.root)
        (self.root / ".gitignore").write_text("captures/\nbin/\nout/\n")
        self.git("init", "-q")
        self.git("add", "-A")
        self.git("commit", "-q", "-m", "first")

    @staticmethod
    def add_tree(root: Path, report: dict | None = None):
        """A Tertius.slnx and a demo stand-in at `root`: the demo writes its report into the run's out folder."""
        root.mkdir(parents=True, exist_ok=True)
        (root / "Tertius.slnx").write_text("<Solution />\n")
        demo = root / "src/Tertius.Demo/bin/publish/Tertius.Demo"
        demo.parent.mkdir(parents=True, exist_ok=True)
        demo.write_text(
            "#!/usr/bin/env bash\n"
            'while [[ $# -gt 0 ]]; do [[ "$1" == --out ]] && out=$2; shift; done\n'
            f"printf '%s\\n' '{json.dumps(report or {'frame': {'meanMs': 10.0}, 'passes': []})}' > \"$out/gpu-timings.json\"\n"
            f"printf 'timed-start\\ntimed-end\\n{SPAN}\\n'\n"
        )
        demo.chmod(0o755)

    def git(self, *args: str) -> str:
        return subprocess.run(["git", *args], cwd=self.root, env=self.env, check=True, capture_output=True,
                              text=True).stdout.strip()

    def run(self, tool: str, *args: str, cwd: Path | None = None) -> subprocess.CompletedProcess:
        return subprocess.run(["bash", str(self.root / "tools" / tool), *args], cwd=cwd or self.root, env=self.env,
                              capture_output=True, text=True, check=False, timeout=60)

    def timing(self, cwd: Path | None = None) -> subprocess.CompletedProcess:
        # In an ignored folder, so that the script is no uncommitted change of the tree.
        script = self.root / "captures/script.json"
        script.parent.mkdir(exist_ok=True)
        script.write_text("{}")
        return self.run("demo-timing.sh", str(self.root / "out"), str(script), cwd=cwd)


class TreeCheck(unittest.TestCase):
    def setUp(self):
        folder = tempfile.TemporaryDirectory(prefix="tree-check-test-")
        self.addCleanup(folder.cleanup)
        self.repo = Repository(Path(folder.name).resolve())

    def test_the_timing_names_the_trees_path_and_commit_in_its_output_and_its_record(self):
        result = self.repo.timing()

        self.assertEqual(result.returncode, 0, result.stderr)
        commit = self.repo.git("rev-parse", "HEAD")
        self.assertIn(f"Tree: {self.repo.root} at commit {commit}", result.stdout)
        record = json.loads((self.repo.root / "out/gpu-timings.json").read_text())
        self.assertEqual(record["treePath"], str(self.repo.root))
        self.assertEqual(record["commit"], commit)
        self.assertFalse(record["uncommittedChanges"])
        self.assertIn(SPAN, result.stdout, "the run's own lines still follow")

    def test_the_timing_marks_a_tree_with_uncommitted_changes(self):
        (self.repo.root / "src/Tertius.Demo/Changed.cs").write_text("// an edit that no commit holds\n")

        result = self.repo.timing()

        self.assertEqual(result.returncode, 0, result.stderr)
        self.assertIn("with uncommitted changes", result.stdout)
        record = json.loads((self.repo.root / "out/gpu-timings.json").read_text())
        self.assertTrue(record["uncommittedChanges"])

    def test_the_timing_fails_from_a_nested_export_without_its_own_git_and_runs_nothing(self):
        export = self.repo.root / "captures/main-tree"
        Repository.add_tree(export)

        result = self.repo.timing(cwd=export)

        self.assertNotEqual(result.returncode, 0)
        self.assertIn(str(export), result.stderr)
        self.assertIn("git init", result.stderr)
        self.assertFalse((self.repo.root / "out/gpu-timings.json").exists(), "the enclosing tree's demo must not run")

    def test_a_nested_export_with_its_own_git_is_timed_as_its_own_tree(self):
        export = self.repo.root / "captures/main-tree"
        Repository.add_tree(export)
        nested = Repository.__new__(Repository)
        nested.root, nested.env = export, self.repo.env
        nested.git("init", "-q")
        nested.git("add", "-A")
        nested.git("commit", "-q", "-m", "export")

        result = self.repo.timing(cwd=export)

        self.assertEqual(result.returncode, 0, result.stderr)
        self.assertIn(f"Tree: {export} at commit {nested.git('rev-parse', 'HEAD')}", result.stdout)

    def test_the_timing_from_a_subfolder_of_the_tree_times_the_tree(self):
        (self.repo.root / "captures/notes").mkdir(parents=True)
        commit = self.repo.git("rev-parse", "HEAD")
        for folder in ["src/Tertius.Demo", "captures/notes"]:
            with self.subTest(folder=folder):
                result = self.repo.timing(cwd=self.repo.root / folder)

                self.assertEqual(result.returncode, 0, result.stderr)
                self.assertIn(f"Tree: {self.repo.root} at commit {commit}", result.stdout)

    def test_the_timing_fails_in_a_tree_without_a_commit_and_runs_nothing(self):
        export = self.repo.root / "captures/main-tree"
        Repository.add_tree(export)
        subprocess.run(["git", "init", "-q"], cwd=export, env=self.repo.env, check=True, capture_output=True)

        result = self.repo.timing(cwd=export)

        self.assertNotEqual(result.returncode, 0)
        self.assertIn(f"{export} has no commit", result.stderr)
        self.assertFalse((self.repo.root / "out/gpu-timings.json").exists(), "the demo must not run")

    def record_dotnet_calls(self) -> Path:
        """Replaces the `dotnet` stand-in with one that appends its working directory and arguments to the returned file."""
        calls = self.repo.commands.parent / "dotnet.calls"
        (self.repo.commands / "dotnet").write_text(f'#!/usr/bin/env bash\necho "$PWD $*" >> "{calls}"\n')
        return calls

    def test_the_publish_command_fails_from_a_nested_export_without_its_own_git_and_publishes_nothing(self):
        export = self.repo.root / "captures/main-tree"
        Repository.add_tree(export)
        calls = self.record_dotnet_calls()

        result = self.repo.run("demo-publish.sh", cwd=export)

        self.assertEqual(result.returncode, 2)
        self.assertIn(str(export), result.stderr)
        self.assertIn("git init", result.stderr)
        self.assertEqual(result.stdout, "", "no binary path of the enclosing tree")
        self.assertFalse(calls.exists(), "the enclosing tree must not publish")

    def test_the_publish_command_from_a_subfolder_publishes_the_tree_and_prints_its_binary(self):
        calls = self.record_dotnet_calls()

        result = self.repo.run("demo-publish.sh", cwd=self.repo.root / "src/Tertius.Demo")

        self.assertEqual(result.returncode, 0, result.stderr)
        self.assertEqual(result.stdout, f"{self.repo.root}/src/Tertius.Demo/bin/publish/Tertius.Demo\n")
        [call] = calls.read_text().splitlines()
        self.assertTrue(call.startswith(f"{self.repo.root} publish src/Tertius.Demo "), call)

    def test_the_trace_and_the_test_runner_fail_from_a_nested_export_too(self):
        export = self.repo.root / "captures/main-tree"
        Repository.add_tree(export)
        # A Linux machine outside the dev shell, as in CI: the tree's message must come before the trace's own checks
        # of the platform and the shell.
        uname = self.repo.commands / "uname"
        uname.write_text("#!/usr/bin/env bash\necho Linux\n")
        uname.chmod(0o755)
        self.repo.env.pop("TERTIUS_VULKAN_DIR", None)
        for tool, args in [("gpu-trace.sh", ["script.json"]), ("test-all.sh", ["-m", "Core"])]:
            with self.subTest(tool=tool):
                result = self.repo.run(tool, *args, cwd=export)

                self.assertNotEqual(result.returncode, 0)
                self.assertIn(str(export), result.stderr)
                self.assertIn("git init", result.stderr)


if __name__ == "__main__":
    unittest.main()
