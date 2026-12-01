#!/usr/bin/env python3
"""Tool code. A guard for the files that the GPU worker's image builds its dev shell from (#113).

    nix develop --command python3 -I tools/runpod/test_image_inputs.py

The image (tools/runpod/Dockerfile) evaluates the flake in a folder that holds only the files that the Dockerfile copies
there. So each repository file that flake.nix or a native/**/*.nix file names by a relative path (`./native/joltc.nix`,
`${./native/x.sh}`, `../tools/x.patch`), read from the folder of the file that names it, must also be:

1. copied by the Dockerfile into the flake's folder at the same relative place, or the image build fails;
2. a trigger path of .github/workflows/gpu-image.yml, or a change of it on main builds no new image;
3. under a path of handler.SHELL_PATHS, the files that the worker and the queue script compare to tell one dev shell
   from another, or a job runs in a dev shell that differs from its commit's.
"""

import importlib.util
import posixpath
import re
import unittest
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
spec = importlib.util.spec_from_file_location("handler", Path(__file__).with_name("handler.py"))
handler = importlib.util.module_from_spec(spec)
spec.loader.exec_module(handler)

# The folder of the image that holds the flake (tools/runpod/Dockerfile, "The dev shell").
FLAKE_FOLDER = "/opt/tertius-flake"
# A relative path literal of the Nix language: ./ or ../ and a name, also a name that starts with a dot (./.githooks,
# ./.), and not part of a longer path or a URL.
NIX_RELATIVE_PATH = re.compile(r"(?<![\w./~-])(\.\.?/[\w.+-][\w./+-]*)")


def paths_of_nix(text, folder):
    """The repository paths that the Nix text of a file in `folder` names by a relative path, without comment lines."""
    code = "\n".join(line for line in text.splitlines() if not line.lstrip().startswith("#"))
    return sorted({posixpath.normpath(posixpath.join(folder, path)) for path in NIX_RELATIVE_PATH.findall(code)})


def files_of(path):
    """The repository files that `path` stands for: the file itself, or every file below a folder."""
    folder = ROOT / path
    if not folder.is_dir():
        return [path]
    return sorted(file.relative_to(ROOT).as_posix() for file in folder.rglob("*") if file.is_file())


def copies_into_flake_folder(dockerfile):
    """The Dockerfile's copies into the flake's folder, as (repository path, path in the flake's folder) pairs."""
    pairs = []
    for line in dockerfile.splitlines():
        words = line.split()
        if len(words) < 3 or words[0] != "COPY" or any(word.startswith("--") for word in words):
            continue
        *sources, destination = words[1:]
        if destination.rstrip("/") != FLAKE_FOLDER and not destination.startswith(FLAKE_FOLDER + "/"):
            continue
        place = destination[len(FLAKE_FOLDER):].strip("/")
        for source in sources:
            # A destination that ends with / is a folder that takes each source under its own name.
            target = f"{place}/{Path(source).name}".lstrip("/") if destination.endswith("/") else place
            pairs.append((source.rstrip("/"), target))
    return pairs


def is_copied_in_place(path, copies):
    """Whether one copy puts the repository's `path` at the same relative place in the flake's folder."""
    return is_under(path, [source for source, target in copies if source == target])


def trigger_paths(workflow):
    """The `paths:` entries of the workflow's push trigger."""
    block = workflow.split("    paths:\n", 1)[1]
    paths = []
    for line in block.splitlines():
        if not line.startswith("      - "):
            break
        paths.append(line.removeprefix("      - ").strip())
    return paths


def is_triggered_by(path, patterns):
    """Whether a change of `path` matches one of the workflow's `paths:` patterns, as GitHub matches them: `**` matches
    any characters, and `*` matches any characters but /. Another pattern character, such as ?, matches only itself, so
    the guard fails on it rather than pass a file that it cannot place."""
    for pattern in patterns:
        expression = "".join(
            ".*" if part == "**" else "[^/]*" if part == "*" else re.escape(part)
            for part in re.split(r"(\*\*|\*)", pattern))
        if re.fullmatch(expression, path):
            return True
    return False


def is_under(path, folders):
    """Whether `path` is one of `folders` or lies below one of them, as git reads a path."""
    return any(path == folder or path.startswith(folder + "/") for folder in folders)


class TheFlakeOfTheGpuImage(unittest.TestCase):
    def setUp(self):
        named = {path for nix in [ROOT / "flake.nix", *(ROOT / "native").rglob("*.nix")]
                 for path in paths_of_nix(nix.read_text(), nix.parent.relative_to(ROOT).as_posix())}
        self.flake_paths = sorted({file for path in named for file in files_of(path)})
        self.assertIn("native/host-nvidia-vulkan.sh", self.flake_paths)
        self.assertIn("native/moltenvk-execution-dependencies.patch", self.flake_paths)

    def test_names_only_files_that_the_image_copies_into_its_flake_folder(self):
        copies = copies_into_flake_folder((ROOT / "tools" / "runpod" / "Dockerfile").read_text())

        missing = [path for path in self.flake_paths if not is_copied_in_place(path, copies)]

        self.assertEqual(missing, [], "the flake names files that tools/runpod/Dockerfile does not copy")

    def test_names_only_files_whose_change_builds_a_new_image(self):
        triggers = trigger_paths((ROOT / ".github" / "workflows" / "gpu-image.yml").read_text())

        missing = [path for path in self.flake_paths if not is_triggered_by(path, triggers)]

        self.assertEqual(missing, [], "the flake names files outside the trigger paths of gpu-image.yml")

    def test_names_only_files_that_the_worker_compares_as_its_dev_shell(self):
        missing = [path for path in self.flake_paths if not is_under(path, handler.SHELL_PATHS)]

        self.assertEqual(missing, [], "the flake names files outside handler.SHELL_PATHS")


class TheGuardsReading(unittest.TestCase):
    """The guard's parsers on small texts, so that a parser that finds nothing cannot pass the guard."""

    def test_finds_interpolated_bare_dot_led_and_parent_paths_and_skips_comments_and_urls(self):
        text = "\n".join([
            "x = pkgs.callPackage ./native/joltc.nix { };",
            "  source ${./native/host.sh}",
            "  source ${./.githooks/pre-commit}",
            "  # see ./tools/old.sh",
            '  url = "https://example.invalid/a./b";',
            "  up = ../outside.nix;",
        ])

        self.assertEqual(paths_of_nix(text, "."), ["../outside.nix", ".githooks/pre-commit", "native/host.sh",
                                                   "native/joltc.nix"])

    def test_a_folder_stands_for_every_file_below_it(self):
        self.assertIn("native/stbn.c", files_of("native"))
        self.assertNotIn("native", files_of("native"))
        self.assertEqual(files_of("flake.nix"), ["flake.nix"])

    def test_reads_a_path_from_the_folder_of_its_file(self):
        text = "patches = [ ./a.patch ../tools/x.patch ];\nroot = ./.;"

        self.assertEqual(paths_of_nix(text, "native"), ["native", "native/a.patch", "tools/x.patch"])
        self.assertEqual(paths_of_nix("src = ./.;", "."), ["."])

    def test_reads_the_copies_into_the_flake_folder_with_their_places(self):
        dockerfile = "\n".join([
            "COPY flake.nix flake.lock /opt/tertius-flake/",
            "COPY native /opt/tertius-flake/native",
            "COPY tools/runpod/provision.sh /opt/tertius-flake/provision.sh",
            "COPY . /opt/tertius",
        ])

        self.assertEqual(copies_into_flake_folder(dockerfile), [
            ("flake.nix", "flake.nix"),
            ("flake.lock", "flake.lock"),
            ("native", "native"),
            ("tools/runpod/provision.sh", "provision.sh"),
        ])

    def test_a_file_copied_to_another_place_does_not_count_as_copied(self):
        copies = [("native", "native"), ("tools/runpod/provision.sh", "provision.sh")]

        self.assertTrue(is_copied_in_place("native/a/b.sh", copies))
        self.assertTrue(is_copied_in_place("flake.lock", [("flake.lock", "flake.lock")]))
        self.assertFalse(is_copied_in_place("tools/runpod/provision.sh", copies))
        self.assertFalse(is_copied_in_place("nativeish/a.sh", copies))

    def test_a_trigger_pattern_matches_as_github_matches_it(self):
        patterns = ["flake.nix", "native/**", "tools/*.py"]

        self.assertTrue(is_triggered_by("native/a/x.sh", patterns))
        self.assertTrue(is_triggered_by("flake.nix", patterns))
        self.assertTrue(is_triggered_by("tools/a.py", patterns))
        self.assertFalse(is_triggered_by("tools/runpod/a.py", patterns))
        self.assertFalse(is_triggered_by("flake.nix.bak", patterns))
        self.assertFalse(is_triggered_by("native", ["native/**"]))
        self.assertFalse(is_triggered_by("tools/dev-shell-hooks.sh", patterns))

    def test_a_shell_path_holds_itself_and_the_files_below_it(self):
        self.assertTrue(is_under("native/x.sh", ["native"]))
        self.assertTrue(is_under("flake.nix", ["flake.nix"]))
        self.assertFalse(is_under("nativeish/x.sh", ["native"]))
        self.assertFalse(is_under("tools/dev-shell-hooks.sh", ["flake.nix", "native"]))

    def test_reads_the_trigger_paths_of_the_push(self):
        workflow = ("on:\n  push:\n    branches: [main]\n    paths:\n      - flake.nix\n      - native/**\n    tags: [x]\n"
                    "jobs:\n  build:\n    steps:\n      - uses: actions/checkout@v4\n")

        self.assertEqual(trigger_paths(workflow), ["flake.nix", "native/**"])


if __name__ == "__main__":
    unittest.main()
