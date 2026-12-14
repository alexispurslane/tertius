#!/usr/bin/env python3
"""Tool code. Tests for local interleaved GPU A/B timing (tools/ab-timing/ab_run.sh and ab_report.py).

    nix develop --command python3 -I tools/test_ab_timing.py

Uses the standard library only.
"""

import contextlib
import importlib.util
import io
import json
import os
import subprocess
import tempfile
import unittest
from pathlib import Path

AB_DIR = Path(__file__).resolve().with_name("ab-timing")
spec = importlib.util.spec_from_file_location("ab_report", AB_DIR / "ab_report.py")
ab_report = importlib.util.module_from_spec(spec)
spec.loader.exec_module(ab_report)


def timings(span: float, passes: dict) -> dict:
    """A gpu-timings.json of one headless run, as the demo writes it."""
    return {"frame": {"frames": 119, "medianMs": span},
            "passes": [{"pass": name, "frames": 119, "medianMs": ms} for name, ms in passes.items()]}


class Report(unittest.TestCase):
    def setUp(self):
        self.folder = tempfile.TemporaryDirectory()
        self.root = Path(self.folder.name)

    def tearDown(self):
        self.folder.cleanup()

    def run_of(self, tree: str, run: int, span: float, light: float, capture: float = 2.0):
        folder = self.root / "out" / tree / f"run-{run}"
        folder.mkdir(parents=True)
        (folder / "gpu-timings.json").write_text(json.dumps(timings(span, {"direct light": light, "capture": capture})))

    def loads(self, rows: list):
        """out/loads.csv as ab_run.sh writes it: one row per run, (tree, run, CPU threads, load at start, at end)."""
        lines = ["tree,run,threads,start_load,end_load"] + [",".join(str(cell) for cell in row) for row in rows]
        (self.root / "out" / "loads.csv").write_text("\n".join(lines) + "\n")

    def test_a_run_under_a_load_above_the_bar_is_left_out_of_the_comparison(self):
        # Session 4 of #82 on aleph started at a 1-minute load of 88 on 32 threads, and 8 of 10 runs of main took 11.9
        # to 12.8 ms. Sessions that started at 4 to 43 gave 8.80 to 9.19 ms in 29 of 30 runs.
        for run, (base, variant) in enumerate([(8.8, 8.8), (12.5, 8.9), (12.6, 8.7)], 1):
            self.run_of("main", run, base + 2.0, 2.0)
            self.run_of("cut", run, variant + 2.0, 2.0)
        self.loads([("main", 1, 32, 10.0, 12.0), ("main", 2, 32, 88.0, 116.0), ("main", 3, 32, 30.0, 70.0),
                    ("cut", 1, 32, 10.0, 12.0), ("cut", 2, 32, 40.0, 46.0), ("cut", 3, 32, 12.0, 9.0)])
        runs = ab_report.read(self.root)
        self.assertEqual([run.loaded for run in runs["main"]], [False, True, True],
                         "a run is loaded when its higher 1-minute load passes 2 per CPU thread")
        result = ab_report.compare(runs, base="main")["cut"]
        self.assertAlmostEqual(result.base_ms, 8.8)
        self.assertAlmostEqual(result.delta_ms, 0.0, msg="the plain medians would give -3.7 ms from the load alone")
        self.assertEqual((result.base_runs, result.variant_runs), (1, 3))
        self.assertFalse(result.loaded)

    def test_the_report_marks_each_loaded_run_and_says_which_runs_it_compares(self):
        for run, (base, variant) in enumerate([(8.8, 8.8), (12.5, 8.9), (8.9, 8.7)], 1):
            self.run_of("main", run, base + 2.0, 2.0)
            self.run_of("cut", run, variant + 2.0, 2.0)
        self.loads([("main", 1, 32, 10.0, 12.0), ("main", 2, 32, 88.0, 116.0), ("main", 3, 32, 30.0, 40.0),
                    ("cut", 1, 32, 10.0, 12.0), ("cut", 2, 32, 40.0, 46.0), ("cut", 3, 32, 12.0, 9.0)])
        report = io.StringIO()
        with contextlib.redirect_stdout(report):
            self.assertEqual(ab_report.main([str(self.root)]), 0)
        text = report.getvalue()
        self.assertIn("main: median 8.900, runs 8.800, 12.500*, 8.900", text)
        self.assertIn("1 of 3 runs above the load bar", text)
        self.assertIn("median of the other runs 8.850", text, "the median that the comparison uses")
        self.assertIn("cut against main on 2 runs of main and 3 of cut under the load bar: -0.050 ms", text)
        self.assertNotIn("1 runs", text)

    def test_too_few_runs_under_the_bar_give_no_verdict_on_the_separation(self):
        # One run of main is left under the bar. Against 3 runs of an equal tree, it lies outside their range with a
        # chance of 2 in 4, so "every run differs" would carry no evidence.
        for run, (base, variant) in enumerate([(8.6, 8.8), (12.5, 8.9), (12.6, 8.7)], 1):
            self.run_of("main", run, base + 2.0, 2.0)
            self.run_of("cut", run, variant + 2.0, 2.0)
        self.loads([("main", 1, 32, 10.0, 12.0), ("main", 2, 32, 88.0, 90.0), ("main", 3, 32, 70.0, 70.0),
                    ("cut", 1, 32, 10.0, 12.0), ("cut", 2, 32, 40.0, 46.0), ("cut", 3, 32, 12.0, 9.0)])
        result = ab_report.compare(ab_report.read(self.root), base="main")["cut"]
        self.assertFalse(result.judged)
        self.assertFalse(result.separated)
        report = io.StringIO()
        with contextlib.redirect_stdout(report):
            self.assertEqual(ab_report.main([str(self.root)]), 0)
        self.assertIn("too few runs under the load bar to judge", report.getvalue())
        self.assertNotIn("every run differs", report.getvalue())

    def test_a_tree_without_a_run_under_the_bar_is_compared_on_all_runs_with_a_warning(self):
        for run, (base, variant) in enumerate([(12.4, 8.8), (12.5, 8.9)], 1):
            self.run_of("main", run, base + 2.0, 2.0)
            self.run_of("cut", run, variant + 2.0, 2.0)
        self.loads([("main", 1, 32, 90.0, 100.0), ("main", 2, 32, 88.0, 116.0),
                    ("cut", 1, 32, 10.0, 12.0), ("cut", 2, 32, 40.0, 46.0)])
        result = ab_report.compare(ab_report.read(self.root), base="main")["cut"]
        self.assertTrue(result.loaded)
        self.assertEqual((result.base_runs, result.variant_runs), (2, 2))
        report = io.StringIO()
        with contextlib.redirect_stdout(report):
            self.assertEqual(ab_report.main([str(self.root)]), 0)
        self.assertIn("main has no run under the load bar", report.getvalue())

    def test_runs_without_a_load_record_count_as_under_the_bar(self):
        for run in (1, 2):
            self.run_of("main", run, 12.0, 2.0)
            self.run_of("cut", run, 11.0, 1.0)
        runs = ab_report.read(self.root)
        self.assertEqual([run.loaded for run in runs["main"]], [False, False], "a folder from before #82 has no loads")
        self.assertEqual(ab_report.compare(runs, base="main")["cut"].base_runs, 2)

    def test_each_tree_holds_the_frame_span_of_each_run_without_the_capture(self):
        self.run_of("main", 1, 11.0, 2.0, capture=2.5)
        self.run_of("main", 2, 11.2, 2.1, capture=2.3)
        runs = ab_report.read(self.root)
        self.assertEqual(sorted(runs), ["main"])
        self.assertEqual([round(run.span, 3) for run in runs["main"]], [8.5, 8.9],
                         "the headless readback is not the renderer's work (ter-fw73)")

    def test_a_variant_whose_runs_all_lie_below_the_bases_runs_is_a_measured_gain(self):
        for run, (base, variant) in enumerate([(10.0, 9.0), (10.2, 9.1), (10.1, 9.2)], 1):
            self.run_of("main", run, base + 2.0, 2.0)
            self.run_of("cut", run, variant + 2.0, 1.0)
        result = ab_report.compare(ab_report.read(self.root), base="main")["cut"]
        self.assertAlmostEqual(result.delta_ms, 9.1 - 10.1)
        self.assertAlmostEqual(result.relative, 9.1 / 10.1 - 1)
        self.assertTrue(result.separated)
        report = io.StringIO()
        with contextlib.redirect_stdout(report):
            self.assertEqual(ab_report.main([str(self.root)]), 0)
        self.assertIn("cut against main: -1.000 ms", report.getvalue())
        self.assertNotIn("Mac", report.getvalue())

    def test_a_variant_whose_runs_overlap_the_bases_runs_is_within_the_noise(self):
        for run, (base, variant) in enumerate([(10.0, 9.9), (10.4, 10.3), (10.2, 10.0)], 1):
            self.run_of("main", run, base + 2.0, 2.0)
            self.run_of("same", run, variant + 2.0, 2.0)
        result = ab_report.compare(ab_report.read(self.root), base="main")["same"]
        self.assertFalse(result.separated)

    def test_the_passes_that_moved_most_come_first(self):
        for run in (1, 2):
            self.run_of("main", run, 12.0, 2.0)
            self.run_of("cut", run, 11.0, 1.0)
        moved = ab_report.compare(ab_report.read(self.root), base="main")["cut"].passes
        self.assertEqual(moved[0], ("direct light", 2.0, 1.0))

    def test_a_tree_before_the_rename_of_the_ray_plan_shows_the_pass_on_the_leaving_light_row(self):
        for run in (1, 2):
            folder = self.root / "out" / "main" / f"run-{run}"
            folder.mkdir(parents=True)
            (folder / "gpu-timings.json").write_text(json.dumps(timings(12.0, {"ray plan": 0.27})))
            folder = self.root / "out" / "renamed" / f"run-{run}"
            folder.mkdir(parents=True)
            (folder / "gpu-timings.json").write_text(json.dumps(timings(12.0, {"leaving light": 0.82})))
        moved = ab_report.compare(ab_report.read(self.root), base="main")["renamed"].passes
        self.assertEqual(moved, [("leaving light", 0.27, 0.82)], "#152 renamed the pass, not its work")


class Runner(unittest.TestCase):
    """ab_run.sh interleaves trees across rounds, warms up with the first tree, and works without nvidia-smi."""

    def make_tree(self, root: Path, name: str, span_ms: float, order_log: Path, at: str = "bin/publish") -> Path:
        """A tree whose demo stand-in lies at src/Tertius.Demo/<at>: by default where the ReadyToRun publish puts it."""
        tree = root / name
        demo = tree / "src/Tertius.Demo" / at / "Tertius.Demo"
        demo.parent.mkdir(parents=True)
        demo.write_text(
            "#!/usr/bin/env bash\n"
            "set -euo pipefail\n"
            "out=''\n"
            "while [[ $# -gt 0 ]]; do\n"
            "  if [[ \"$1\" == '--out' ]]; then out=\"$2\"; shift 2; else shift; fi\n"
            "done\n"
            "mkdir -p \"$out\"\n"
            # With AB_TEST_CLOCKS, the run lasts until the clock log holds its header and two samples, or 5 s.
            "if [[ -n \"${AB_TEST_CLOCKS:-}\" ]]; then\n"
            "  for _ in $(seq 500); do (( $(wc -l < \"$AB_TEST_CLOCKS\") >= 3 )) && break; sleep 0.01; done\n"
            "fi\n"
            f"echo \"{name} $out\" >> \"{order_log}\"\n"
            f"cat > \"$out/gpu-timings.json\" <<'JSON'\n"
            + json.dumps(timings(span_ms + 0.3, {"direct light": span_ms, "capture": 0.3}))
            + "\nJSON\n"
            f"echo 'GPU frame span: mean {span_ms + 0.3:.3f} ms, median {span_ms + 0.3:.3f} ms, p95 {span_ms + 0.3:.3f} ms over 120 frames'\n"
        )
        demo.chmod(0o755)
        return tree

    def test_interleaved_rounds_warm_up_once_and_reverse_order_on_even_rounds(self):
        with tempfile.TemporaryDirectory() as folder:
            root = Path(folder)
            order_log = root / "order.txt"
            base = self.make_tree(root, "base-dir", 5.0, order_log)
            variant = self.make_tree(root, "var-dir", 4.0, order_log)
            out_dir = root / "results"
            env = {
                **os.environ,
                "AB_SKIP_BUILD": "1",
                "AB_NO_LOCK": "1",
                "AB_NO_CLOCKS": "1",
            }
            result = subprocess.run(
                [
                    "bash",
                    str(AB_DIR / "ab_run.sh"),
                    str(out_dir),
                    "scripts/fake.json",
                    "3",
                    f"main={base}",
                    f"cut={variant}",
                ],
                env=env,
                capture_output=True,
                text=True,
                check=False,
                timeout=30,
            )
            self.assertEqual(result.returncode, 0, result.stderr + result.stdout)
            calls = [line.split()[0] for line in order_log.read_text().splitlines()]
            self.assertEqual(calls, ["base-dir", "base-dir", "var-dir", "var-dir", "base-dir", "base-dir", "var-dir"])
            self.assertFalse((out_dir / "out" / "warm-up").exists())
            self.assertTrue((out_dir / "out" / "clocks.csv").is_file())
            self.assertTrue((out_dir / "out" / "trees.txt").is_file())
            change = ab_report.compare(ab_report.read(out_dir), base="main")["cut"]
            self.assertAlmostEqual(change.delta_ms, -1.0)
            self.assertTrue(change.separated)

    def test_a_tree_name_with_a_comma_is_refused(self):
        with tempfile.TemporaryDirectory() as folder:
            root = Path(folder)
            base = self.make_tree(root, "base-dir", 5.0, root / "order.txt")
            env = {**os.environ, "AB_SKIP_BUILD": "1", "AB_NO_LOCK": "1", "AB_NO_CLOCKS": "1"}
            result = subprocess.run(
                ["bash", str(AB_DIR / "ab_run.sh"), str(root / "results"), "scripts/fake.json", "1", f"a,b={base}"],
                env=env, capture_output=True, text=True, check=False, timeout=30,
            )

            self.assertEqual(result.returncode, 2, "a comma would split the tree's row of loads.csv")
            self.assertIn("invalid tree name", result.stderr)

    def test_each_run_records_the_load_before_and_after_it(self):
        with tempfile.TemporaryDirectory() as folder:
            root = Path(folder)
            order_log = root / "order.txt"
            base = self.make_tree(root, "base-dir", 5.0, order_log)
            variant = self.make_tree(root, "var-dir", 4.0, order_log)
            loadavg = root / "loadavg"
            loadavg.write_text("9999.00 50.00 40.00 3/2000 12345\n")
            out_dir = root / "results"
            env = {**os.environ, "AB_SKIP_BUILD": "1", "AB_NO_LOCK": "1", "AB_NO_CLOCKS": "1",
                   "AB_LOADAVG": str(loadavg)}
            result = subprocess.run(
                ["bash", str(AB_DIR / "ab_run.sh"), str(out_dir), "scripts/fake.json", "2", f"main={base}",
                 f"cut={variant}"],
                env=env, capture_output=True, text=True, check=False, timeout=30,
            )

            self.assertEqual(result.returncode, 0, result.stderr + result.stdout)
            rows = (out_dir / "out" / "loads.csv").read_text().splitlines()
            self.assertEqual(rows[0], "tree,run,threads,start_load,end_load")
            self.assertEqual([row.split(",")[:2] for row in rows[1:]],
                             [["main", "1"], ["cut", "1"], ["cut", "2"], ["main", "2"]])
            self.assertTrue(all(row.split(",")[3:] == ["9999.00", "9999.00"] for row in rows[1:]))
            self.assertTrue(all(int(row.split(",")[2]) >= 1 for row in rows[1:]))
            self.assertIn("load 9999.00", result.stdout, "the line of each run shows its load")
            runs = ab_report.read(out_dir)
            self.assertTrue(all(run.loaded for tree in runs.values() for run in tree))

    def test_each_tree_runs_the_demo_of_its_own_ready_to_run_publish(self):
        with tempfile.TemporaryDirectory() as folder:
            root = Path(folder)
            order_log = root / "order.txt"
            base = self.make_tree(root, "base-dir", 5.0, order_log, at="standin")
            variant = self.make_tree(root, "var-dir", 4.0, order_log, at="standin")
            # Each tree also holds a stale plain build at the old path, with one span for both. A run of the plain builds
            # gives no difference between the trees.
            for tree in [base, variant]:
                self.make_tree(tree.parent, tree.name, 9.0, order_log, at="bin/Release/net11.0")
            commands = root / "commands"
            commands.mkdir()
            dotnet = commands / "dotnet"
            dotnet.write_text(
                '#!/usr/bin/env bash\necho "$PWD $*" >> "$AB_TEST_CALLS"\n[[ "$1" == publish ]] || exit 0\n'
                'while [[ $# -gt 0 ]]; do [[ "$1" == -o ]] && out=$2; shift; done\n'
                'mkdir -p "$out" && cp src/Tertius.Demo/standin/Tertius.Demo "$out/Tertius.Demo"\n'
            )
            dotnet.chmod(0o755)
            calls = root / "dotnet.calls"
            env = {
                **os.environ,
                "PATH": f"{commands}{os.pathsep}{os.environ['PATH']}",
                "AB_TEST_CALLS": str(calls),
                "AB_NO_LOCK": "1",
                "AB_NO_CLOCKS": "1",
            }
            result = subprocess.run(
                ["bash", str(AB_DIR / "ab_run.sh"), str(root / "results"), "scripts/fake.json", "1",
                 f"main={base}", f"cut={variant}"],
                env=env, capture_output=True, text=True, check=False, timeout=30,
            )

            self.assertEqual(result.returncode, 0, result.stderr + result.stdout)
            published = [line.split()[0] for line in calls.read_text().splitlines() if " publish " in line]
            self.assertEqual(published, [str(base), str(variant)])
            change = ab_report.compare(ab_report.read(root / "results"), base="main")["cut"]
            self.assertAlmostEqual(change.delta_ms, -1.0, msg="both trees ran their published demos")

    @staticmethod
    def make_card(drm: Path, card: str, vendor: str, vram: int, sclk_hz: int | None) -> None:
        """A DRM card folder as sysfs shows it, with a hwmon folder of sensors when it has a shader clock."""
        device = drm / card / "device"
        device.mkdir(parents=True)
        (device / "vendor").write_text(vendor + "\n")
        (device / "mem_info_vram_total").write_text(f"{vram}\n")
        (device / "gpu_busy_percent").write_text("97\n")
        if sclk_hz is not None:
            hwmon = device / "hwmon" / "hwmon3"
            hwmon.mkdir(parents=True)
            for sensor, value in {
                "freq1_input": sclk_hz,
                "freq2_input": 1_250_000_000,
                "temp1_input": 61_000,
                "temp2_input": 74_000,
                "power1_average": 152_000_000,
            }.items():
                (hwmon / sensor).write_text(f"{value}\n")

    def run_with_cards(self, root: Path, extra_env: dict[str, str]) -> tuple[subprocess.CompletedProcess, Path, Path]:
        """
        Runs one fake tree once over a fake DRM tree: two AMD cards and an NVIDIA card with more VRAM than either. The
        larger AMD card, card1, is the discrete GPU that the demo renders on. An AMD card without a hwmon folder,
        card3, has no clocks to read. The run lasts until the clock log holds two samples, taken every 0.01 s.
        """
        drm = root / "drm"
        self.make_card(drm, "card0", "0x1002", 512 * 2**20, sclk_hz=600_000_000)
        self.make_card(drm, "card1", "0x1002", 16 * 2**30, sclk_hz=2_910_000_000)
        self.make_card(drm, "card2", "0x10de", 24 * 2**30, sclk_hz=1_800_000_000)
        self.make_card(drm, "card3", "0x1002", 32 * 2**30, sclk_hz=None)
        base = self.make_tree(root, "base-dir", 5.0, root / "order.txt")
        out_dir = root / "results"
        env = {
            **os.environ,
            "AB_SKIP_BUILD": "1",
            "AB_NO_LOCK": "1",
            "AB_DRM_ROOT": str(drm),
            "AB_CLOCK_INTERVAL": "0.01",
            "AB_TEST_CLOCKS": str(out_dir / "out" / "clocks.csv"),
            **extra_env,
        }
        result = subprocess.run(
            ["bash", str(AB_DIR / "ab_run.sh"), str(out_dir), "scripts/fake.json", "1", f"main={base}"],
            env=env, capture_output=True, text=True, check=False, timeout=30,
        )
        return result, out_dir / "out" / "clocks.csv", drm

    CARD1_SAMPLE = ["2910.0", "1250.0", "61.0", "74.0", "152.0", "97"]

    def test_the_clock_log_samples_the_amd_card_with_the_most_vram_from_the_start(self):
        with tempfile.TemporaryDirectory() as folder:
            result, clocks, drm = self.run_with_cards(Path(folder), {})

            self.assertEqual(result.returncode, 0, result.stderr + result.stdout)
            self.assertEqual(result.stderr, "", "the card search runs in any bash, also one without compgen")
            rows = clocks.read_text().splitlines()
            self.assertEqual(rows[0], "timestamp,phase,sclk_mhz,mclk_mhz,edge_c,junction_c,power_w,busy_pct")
            self.assertEqual(rows[1].split(",")[1:], ["idle", *self.CARD1_SAMPLE], "a sample from before the warm-up")
            self.assertEqual(rows[2].split(",")[2:], self.CARD1_SAMPLE, "the samples go on through the runs")
            self.assertIn(f"clocks: {drm}/card1/device", result.stdout)

    def test_a_named_card_without_a_clock_sensor_falls_back_to_the_search(self):
        with tempfile.TemporaryDirectory() as folder:
            root = Path(folder)
            result, clocks, drm = self.run_with_cards(root, {"AB_AMD_CARD": str(root / "drm" / "card3" / "device")})

            self.assertEqual(result.returncode, 0, result.stderr + result.stdout)
            self.assertIn("has no clock sensor", result.stderr)
            self.assertEqual(clocks.read_text().splitlines()[1].split(",")[2:], self.CARD1_SAMPLE)
            self.assertIn(f"clocks: {drm}/card1/device", result.stdout)


if __name__ == "__main__":
    unittest.main()
