#!/usr/bin/env python3
"""Tool code. The parallel test runner's batches, its concurrency rule, its merge of the result files and its test record.

    nix develop --command python3 -I tools/test_parallel_tests.py

The standard library only. The file loads parallel_tests.py by its path, because python3 -I leaves the script's folder
out of the import path.
"""

import importlib.util
import os
import stat
import subprocess
import sys
import tempfile
import textwrap
import unittest
from pathlib import Path

spec = importlib.util.spec_from_file_location("parallel_tests", Path(__file__).with_name("parallel_tests.py"))
parallel_tests = importlib.util.module_from_spec(spec)
sys.modules["parallel_tests"] = parallel_tests
spec.loader.exec_module(parallel_tests)

Sample = parallel_tests.Sample
Limits = parallel_tests.Limits


def sample(busy=50.0, vram=0.3, idle=0.5, kernel_faults=0):
    return Sample(gpu_busy=busy, vram_used=vram, cpu_idle=idle, kernel_faults=kernel_faults)


class Batches(unittest.TestCase):
    """plan: the test classes in a given number of batches, one batch per test process, balanced by their recorded
    times, the longest batches first."""

    def test_every_class_is_in_exactly_one_batch(self):
        classes = [f"C{i}" for i in range(23)]
        batches = parallel_tests.plan(classes, {c: 1.0 + i for i, c in enumerate(classes)}, count=5)

        flat = [c for b in batches for c in b.classes]
        self.assertEqual(sorted(flat), sorted(classes))

    def test_the_classes_fill_the_given_number_of_batches(self):
        times = {f"C{i}": 1.0 for i in range(20)}

        self.assertEqual(len(parallel_tests.plan(list(times), times, count=6)), 6)

    def test_fewer_classes_than_batches_give_one_batch_per_class(self):
        self.assertEqual(len(parallel_tests.plan(["A", "B"], {}, count=6)), 2)

    def test_the_number_of_batches_does_not_depend_on_the_scale_of_the_times(self):
        # A run under heavy load records every class slower. Its batches must stay as many, or the load grows itself.
        times = {f"C{i}": float(i + 1) for i in range(30)}
        slower = {c: 3.0 * t for c, t in times.items()}

        self.assertEqual([b.classes for b in parallel_tests.plan(list(times), times, count=7)],
                         [b.classes for b in parallel_tests.plan(list(slower), slower, count=7)])

    def test_a_class_longer_than_a_fair_share_is_a_batch_of_its_own(self):
        times = {"Long": 40.0, **{f"C{i}": 1.0 for i in range(10)}}
        batches = parallel_tests.plan(list(times), times, count=3)

        self.assertIn(["Long"], [b.classes for b in batches])

    def test_equal_classes_spread_evenly(self):
        times = {f"C{i}": 2.0 for i in range(10)}
        batches = parallel_tests.plan(list(times), times, count=4)

        self.assertEqual(sorted(len(b.classes) for b in batches), [2, 2, 3, 3])

    def test_the_longest_batch_starts_first(self):
        times = {"A": 1.0, "B": 30.0, "C": 2.0, "D": 12.0}
        batches = parallel_tests.plan(list(times), times, count=3)

        estimates = [b.estimate for b in batches]
        self.assertEqual(estimates, sorted(estimates, reverse=True))
        self.assertEqual(batches[0].classes, ["B"])

    def test_a_class_without_a_recorded_time_counts_as_the_median_of_the_recorded_times(self):
        batches = parallel_tests.plan(["New", "A", "B", "C"], {"A": 1.0, "B": 3.0, "C": 50.0}, count=2)

        self.assertEqual(sum(b.estimate for b in batches), 1.0 + 3.0 + 50.0 + 3.0)

    def test_without_any_recorded_time_every_class_counts_as_one_second(self):
        batches = parallel_tests.plan(["A", "B"], {}, count=1)

        self.assertEqual(sum(b.estimate for b in batches), 2.0)

    def test_the_batches_do_not_depend_on_the_order_of_the_classes(self):
        times = {f"C{i}": float(i % 4 + 1) for i in range(12)}
        forward = parallel_tests.plan(list(times), times, count=4)
        backward = parallel_tests.plan(list(reversed(times)), times, count=4)

        self.assertEqual([b.classes for b in forward], [b.classes for b in backward])


class Filters(unittest.TestCase):
    """wanted: the classes that --class and --class- select."""

    def test_a_class_pattern_also_selects_the_nested_classes_of_its_class(self):
        self.assertTrue(parallel_tests.wanted("N.Outer+Inner", ["N.Outer"], []))
        self.assertFalse(parallel_tests.wanted("N.OuterMore", ["N.Outer"], []))

    def test_an_excluded_pattern_wins_over_an_included_one(self):
        self.assertFalse(parallel_tests.wanted("N.A", ["N.*"], ["N.A"]))

    def test_without_patterns_every_class_is_selected(self):
        self.assertTrue(parallel_tests.wanted("N.A", [], []))


class Concurrency(unittest.TestCase):
    """next_limit: the number of test processes that may run at once, from the last sample of the machine."""

    limits = Limits(start=4, most=32, busy_target=90.0, busy_high=97.0, vram_high=0.85, cpu_idle_low=0.05)

    def test_a_gpu_below_its_target_gets_the_processes_that_would_fill_it_to_the_target(self):
        # 4 processes keep the GPU 60 % busy, so 6 would keep it 90 % busy.
        self.assertEqual(parallel_tests.next_limit(4, 4, sample(busy=60.0), self.limits), 6)

    def test_a_gpu_just_below_its_target_gets_at_least_one_more_process(self):
        self.assertEqual(parallel_tests.next_limit(4, 4, sample(busy=88.0), self.limits), 5)

    def test_a_nearly_idle_gpu_at_most_doubles_the_number_of_processes(self):
        self.assertEqual(parallel_tests.next_limit(4, 4, sample(busy=2.0), self.limits), 8)

    def test_a_growth_stops_at_the_most(self):
        self.assertEqual(parallel_tests.next_limit(20, 20, sample(busy=10.0), self.limits), 32)

    def test_a_free_slot_means_no_more_processes_whatever_the_gpu_says(self):
        self.assertEqual(parallel_tests.next_limit(4, 3, sample(busy=10.0), self.limits), 4)

    def test_a_gpu_at_its_target_keeps_the_number_of_processes(self):
        self.assertEqual(parallel_tests.next_limit(6, 6, sample(busy=92.0), self.limits), 6)

    def test_a_gpu_above_its_high_mark_gets_one_process_fewer(self):
        self.assertEqual(parallel_tests.next_limit(6, 6, sample(busy=99.0), self.limits), 5)

    def test_vram_near_full_gets_one_process_fewer_even_on_an_idle_gpu(self):
        self.assertEqual(parallel_tests.next_limit(6, 6, sample(busy=10.0, vram=0.9), self.limits), 5)

    def test_a_raise_stops_at_the_processes_that_the_free_vram_holds(self):
        # 4 processes use 40 % of VRAM, 10 % each, so 4 more fit below the mark of 85 %.
        self.assertEqual(parallel_tests.next_limit(4, 4, sample(busy=10.0, vram=0.4), self.limits), 8)
        self.assertEqual(parallel_tests.next_limit(6, 6, sample(busy=10.0, vram=0.6), self.limits), 8)

    def test_no_process_starts_that_would_pass_the_vram_mark(self):
        self.assertEqual(parallel_tests.next_limit(6, 6, sample(busy=10.0, vram=0.8), self.limits), 6)
        self.assertEqual(parallel_tests.bound(6, 6, sample(busy=10.0, vram=0.8), self.limits), "vram")

    def test_a_raise_that_did_not_raise_the_gpus_busy_share_stops_the_growth(self):
        # Before the last raise the GPU was 68 % busy. At 70 % it takes no more work: more processes only wait for it.
        self.assertEqual(parallel_tests.next_limit(8, 8, sample(busy=70.0), self.limits, before=68.0), 8)
        self.assertEqual(parallel_tests.bound(8, 8, sample(busy=70.0), self.limits, before=68.0), "no gain")

    def test_a_raise_that_raised_the_gpus_busy_share_lets_the_growth_go_on(self):
        self.assertGreater(parallel_tests.next_limit(8, 8, sample(busy=70.0), self.limits, before=55.0), 8)

    def test_busy_cores_keep_the_number_of_processes_on_an_idle_gpu(self):
        self.assertEqual(parallel_tests.next_limit(6, 6, sample(busy=10.0, idle=0.02), self.limits), 6)

    def test_a_kernel_fault_of_the_gpu_halves_the_number_of_processes(self):
        self.assertEqual(parallel_tests.next_limit(9, 9, sample(kernel_faults=1), self.limits), 4)

    def test_the_number_never_falls_below_one(self):
        self.assertEqual(parallel_tests.next_limit(1, 1, sample(busy=100.0, kernel_faults=2), self.limits), 1)

    def test_the_number_never_passes_the_most(self):
        self.assertEqual(parallel_tests.next_limit(32, 32, sample(busy=5.0), self.limits), 32)

    def test_the_bound_names_what_stopped_the_growth(self):
        self.assertEqual(parallel_tests.bound(6, 6, sample(busy=92.0), self.limits), "gpu busy")
        self.assertEqual(parallel_tests.bound(6, 6, sample(busy=10.0, idle=0.01), self.limits), "cpu")
        self.assertEqual(parallel_tests.bound(6, 6, sample(vram=0.95), self.limits), "vram")
        self.assertEqual(parallel_tests.bound(32, 32, sample(busy=10.0), self.limits), "most")
        self.assertEqual(parallel_tests.bound(6, 3, sample(busy=10.0), self.limits), "queue")
        self.assertEqual(parallel_tests.bound(6, 6, sample(busy=10.0), self.limits), None)


class Memory(unittest.TestCase):
    """operating_limit: the limit at which a run settled, which the next run starts from."""

    def row(self, limit, running, why, base=None):
        # A trace row: seconds, limit, running, GPU busy, VRAM, idle CPU, kernel faults, bound, the limit before the
        # last raise.
        return (0.0, limit, running, 80.0, 0.1, 0.5, 0, why, base)

    def test_a_raise_without_gain_puts_the_knee_at_the_limit_before_that_raise(self):
        rows = [self.row(4, 4, "warm-up"), self.row(8, 8, "", 4), self.row(12, 12, "no gain", 8),
                self.row(12, 12, "gpu busy", 8), self.row(16, 16, "no gain", 12)]

        self.assertEqual(parallel_tests.operating_limit(rows), 8)

    def test_a_gpu_that_a_raise_filled_puts_the_knee_at_the_limit_before_that_raise(self):
        self.assertEqual(parallel_tests.operating_limit([self.row(6, 6, ""), self.row(9, 9, "gpu busy", 6)]), 6)

    def test_a_gpu_full_before_any_raise_puts_the_knee_at_the_first_limit(self):
        self.assertEqual(parallel_tests.operating_limit([self.row(12, 12, "warm-up"), self.row(12, 12, "gpu busy")]), 12)

    def test_a_stop_by_the_queue_the_cores_or_vram_is_no_knee_of_the_gpu(self):
        rows = [self.row(8, 5, "queue"), self.row(8, 8, "cpu"), self.row(8, 8, "vram"), self.row(8, 8, "most")]

        self.assertIsNone(parallel_tests.operating_limit(rows))


RESULT = textwrap.dedent("""\
    <assemblies schema-version="3"><assembly name="x" errors="{errors}" failed="{failed}" passed="{passed}" total="{total}">
    <collection name="GPU">
    <test name="A.T1" type="A" method="T1" result="Pass" time="1.5" />
    <test name="A.T2" type="A" method="T2" result="{second}" time="0.5"><failure><message>boom</message></failure></test>
    <test name="B.T1" type="B" method="T1" result="Skip" time="0" />
    </collection>
    {error_element}
    </assembly></assemblies>
    """)


def result_file(folder, name, second="Pass", errors=0, error_element=""):
    path = Path(folder) / name
    failed = 1 if second == "Fail" else 0
    path.write_text(RESULT.format(errors=errors, failed=failed, passed=3 - failed - 1, total=3, second=second,
                                  error_element=error_element))
    return path


class Results(unittest.TestCase):
    """read_result: the tests, times and failures of one batch's xUnit result file."""

    def test_a_passing_file_gives_its_counts_and_the_time_of_each_class(self):
        with tempfile.TemporaryDirectory() as folder:
            result = parallel_tests.read_result(result_file(folder, "r.xml"))

        self.assertEqual((result.passed, result.failed, result.skipped), (2, 0, 1))
        self.assertEqual(result.class_times, {"A": 2.0, "B": 0.0})
        self.assertEqual(result.test_times, [1.5, 0.5, 0.0])
        self.assertEqual(result.failures, [])

    def test_a_failed_test_is_a_failure_with_its_name_and_message(self):
        with tempfile.TemporaryDirectory() as folder:
            result = parallel_tests.read_result(result_file(folder, "r.xml", second="Fail"))

        self.assertEqual(result.failed, 1)
        self.assertEqual(len(result.failures), 1)
        self.assertIn("A.T2", result.failures[0])
        self.assertIn("boom", result.failures[0])

    def test_an_error_outside_any_test_is_a_failure(self):
        # The shared device's fixture throws at its end when the destroy of the device reports an object still alive.
        error = ('<errors><error type="assembly-cleanup" name="SharedGpuDevice"><failure>'
                 '<message>leak 05137</message></failure></error></errors>')
        with tempfile.TemporaryDirectory() as folder:
            result = parallel_tests.read_result(result_file(folder, "r.xml", errors=1, error_element=error))

        self.assertEqual(result.failed, 1)
        self.assertIn("leak 05137", result.failures[0])

    def test_a_missing_file_is_a_failure(self):
        with tempfile.TemporaryDirectory() as folder:
            result = parallel_tests.read_result(Path(folder) / "missing.xml")

        self.assertEqual(result.failed, 1)
        self.assertIn("no result file", result.failures[0])


class TestRecord(unittest.TestCase):
    """settle_record: the record that tells the pre-commit hook that a full run passed on the code of the build."""

    def setUp(self):
        self.folder = tempfile.TemporaryDirectory()
        self.record = Path(self.folder.name) / "tertius-tested" / "Checked" / "Tertius.Rendering.Tests"

    def tearDown(self):
        self.folder.cleanup()

    def test_a_full_passing_run_writes_the_code_hash(self):
        parallel_tests.settle_record(self.record, "abc123", passed=5, failed=0)

        self.assertEqual(self.record.read_text(), "abc123\n")

    def test_a_failed_test_deletes_the_record(self):
        self.record.parent.mkdir(parents=True)
        self.record.write_text("old\n")

        parallel_tests.settle_record(self.record, "abc123", passed=5, failed=1)

        self.assertFalse(self.record.exists())

    def test_a_run_without_tests_leaves_the_record(self):
        self.record.parent.mkdir(parents=True)
        self.record.write_text("old\n")

        parallel_tests.settle_record(self.record, "abc123", passed=0, failed=0)

        self.assertEqual(self.record.read_text(), "old\n")

    def test_the_record_path_comes_from_the_stamp_and_the_build_folder(self):
        build = Path(self.folder.name) / "tests" / "Tertius.Rendering.Tests" / "bin" / "Checked" / "net11.0"
        build.mkdir(parents=True)
        (build / "code-tree.txt").write_text("abc123\n/repo/.git\n")

        tree, record = parallel_tests.record_of(build / "Tertius.Rendering.Tests")

        self.assertEqual(tree, "abc123")
        self.assertEqual(record, Path("/repo/.git/tertius-tested/Checked/Tertius.Rendering.Tests"))

    def test_a_build_without_a_stamp_has_no_record(self):
        self.assertIsNone(parallel_tests.record_of(Path(self.folder.name) / "bin" / "Checked" / "net11.0" / "T"))


FAKE_RUNNER = textwrap.dedent("""\
    #!/usr/bin/env bash
    # A fake xUnit v3 test executable: -list classes/json lists A, B, C, Fails. A run writes one passing test per
    # class named with -class, and a failing one for the class Fails. It logs each run's classes and its variable.
    if [ "$1" = -list ]; then echo '["A","B","C","Fails"]'; exit 0; fi
    out=; classes=()
    while [ $# -gt 0 ]; do
      case $1 in
        -class) classes+=("$2"); shift 2 ;;
        -result-xml) out=$2; shift 2 ;;
        *) shift ;;
      esac
    done
    echo "run ${classes[*]} held=${TERTIUS_GPU_LOCK_HELD-}" >> "$(dirname "$0")/runs.log"
    fail=0
    {
      echo '<assemblies><assembly><collection name="GPU">'
      for c in "${classes[@]}"; do
        if [ "$c" = Fails ]; then
          fail=1
          echo "<test name=\\"$c.T\\" type=\\"$c\\" result=\\"Fail\\" time=\\"0.1\\"><failure><message>no</message></failure></test>"
        else
          echo "<test name=\\"$c.T\\" type=\\"$c\\" result=\\"Pass\\" time=\\"0.1\\" />"
        fi
      done
      echo '</collection></assembly></assemblies>'
    } > "$out"
    exit $fail
    """)


class WholeRun(unittest.TestCase):
    """main: a whole run of a fake test executable, with no GPU to read."""

    def setUp(self):
        self.folder = tempfile.TemporaryDirectory()
        self.build = Path(self.folder.name) / "bin" / "Checked" / "net11.0"
        self.build.mkdir(parents=True)
        self.exe = self.build / "Fake.Tests"
        self.exe.write_text(FAKE_RUNNER)
        self.exe.chmod(self.exe.stat().st_mode | stat.S_IXUSR)
        self.git = Path(self.folder.name) / "git"
        (self.build / "code-tree.txt").write_text(f"tree1\n{self.git}\n")
        self.out = Path(self.folder.name) / "out"

    def tearDown(self):
        self.folder.cleanup()

    def run_tool(self, *args):
        # The runner takes the GPU lock through tools/gpu-lock.sh, here at paths of the test's own.
        env = {k: v for k, v in os.environ.items() if k != "TERTIUS_GPU_LOCK_HELD"}
        env.update(TERTIUS_GPU_LOCK=str(Path(self.folder.name) / "lock"),
                   TERTIUS_GPU_QUEUE=str(Path(self.folder.name) / "queue"))
        return subprocess.run([sys.executable, "-I", str(Path(__file__).with_name("parallel_tests.py")), str(self.exe),
                               "--out", str(self.out), *args], capture_output=True, text=True, env=env, timeout=60)

    def test_a_run_of_passing_classes_passes_and_writes_the_record(self):
        done = self.run_tool("--class-", "Fails")

        self.assertEqual(done.returncode, 0, done.stdout + done.stderr)
        self.assertFalse((self.git / "tertius-tested" / "Checked" / "Fake.Tests").exists(),
                         "a run that leaves out a class is not a full run")

    def test_a_full_run_with_a_failure_fails_names_the_test_and_writes_no_record(self):
        done = self.run_tool()

        self.assertEqual(done.returncode, 1)
        self.assertIn("\nfailed Fails.T\n", done.stdout)
        self.assertFalse((self.git / "tertius-tested" / "Checked" / "Fake.Tests").exists())

    def test_the_run_ends_with_the_summary_lines_of_dotnet_test(self):
        # tools/test-all.sh and the pre-commit hook read these lines from every test run.
        done = self.run_tool()

        self.assertTrue(done.stdout.endswith("  total: 4\n  failed: 1\n  succeeded: 3\n  skipped: 0\n"), done.stdout)

    def test_the_class_filters_of_dotnet_test_select_classes_too(self):
        done = self.run_tool("--filter-class", "A", "--filter-not-class", "Fails")

        self.assertEqual(done.returncode, 0, done.stdout + done.stderr)
        self.assertEqual((self.build / "runs.log").read_text().split()[1:-1], ["A"])

    def test_a_filter_that_matches_no_class_exits_with_the_code_8_of_dotnet_test(self):
        self.assertEqual(self.run_tool("--class", "Nothing").returncode, 8)

    def test_fewer_tests_than_the_minimum_expected_fail_the_run(self):
        done = self.run_tool("--class", "A", "--minimum-expected-tests", "2")

        self.assertEqual(done.returncode, 1)

    def test_every_class_runs_once_with_the_lock_marked_as_held(self):
        self.run_tool()

        runs = (self.build / "runs.log").read_text().splitlines()
        ran = sorted(c for line in runs for c in line.split()[1:] if not c.startswith("held="))
        self.assertEqual(ran, ["A", "B", "C", "Fails"])
        self.assertTrue(all("held=shared" in line for line in runs))

    def test_a_class_filter_runs_only_the_matching_classes(self):
        self.run_tool("--class", "A", "--class", "C")

        runs = (self.build / "runs.log").read_text()
        self.assertIn("A", runs)
        self.assertNotIn("B", runs)

    def test_a_full_passing_run_writes_the_record_and_the_class_times(self):
        self.exe.write_text(FAKE_RUNNER.replace('"A","B","C","Fails"', '"A","B","C"'))

        done = self.run_tool()

        self.assertEqual(done.returncode, 0, done.stdout + done.stderr)
        self.assertEqual((self.git / "tertius-tested" / "Checked" / "Fake.Tests").read_text(), "tree1\n")
        self.assertTrue((self.git / "tertius-test-times" / "Checked" / "Fake.Tests.json").exists())

    def test_a_run_starts_a_quarter_below_the_processes_that_filled_the_gpu_in_the_last_full_run(self):
        # A run cannot see the GPU full at fewer processes than it started with, so it starts below the last count, and
        # the remembered count can fall as well as rise.
        memory = self.git / "tertius-test-times" / "Checked" / "Fake.Tests.json"
        memory.parent.mkdir(parents=True)
        memory.write_text('{"classes": {"A": 1.0}, "limit": 12}')

        done = self.run_tool("--class", "A")

        self.assertIn("starting with 9 at once", done.stdout)

    def test_a_run_without_a_memory_starts_at_the_start_option(self):
        done = self.run_tool("--class", "A", "--start", "2")

        self.assertIn("starting with 2 at once", done.stdout)


if __name__ == "__main__":
    unittest.main()
