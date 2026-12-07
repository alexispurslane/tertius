#!/usr/bin/env python3
"""Tool code. The parallel test runner's batches, its concurrency rule, its merge of the result files and its test record.

    nix develop --command python3 -I tools/test_parallel_tests.py

The standard library only. The file loads parallel_tests.py by its path, because python3 -I leaves the script's folder
out of the import path.
"""

import contextlib
import importlib.util
import io
import json
import os
import stat
import subprocess
import sys
import tempfile
import signal
import textwrap
import time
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
        # The fill gives A, B and C a batch each, then D joins C's batch: that batch is the longest, but it was made last.
        times = {"A": 5.0, "B": 4.0, "C": 3.0, "D": 3.0}
        batches = parallel_tests.plan(list(times), times, count=3)

        estimates = [b.estimate for b in batches]
        self.assertEqual(estimates, sorted(estimates, reverse=True))
        self.assertEqual(batches[0].classes, ["C", "D"])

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

    def test_a_machine_without_a_vram_reading_grows_by_doubling(self):
        self.assertEqual(parallel_tests.next_limit(4, 4, sample(busy=0.0, vram=0.0), self.limits), 8)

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

    def test_a_gpu_exactly_at_the_target_share_takes_no_more_processes(self):
        # The target is a share to reach, not one to pass: one more process at the target only waits for the GPU.
        at_target = sample(busy=self.limits.busy_target)

        self.assertEqual(parallel_tests.bound(6, 6, at_target, self.limits), "gpu busy")
        self.assertEqual(parallel_tests.bound(6, 6, sample(busy=10.0, idle=0.01), self.limits), "cpu")
        self.assertEqual(parallel_tests.bound(6, 6, sample(vram=0.95), self.limits), "vram")
        self.assertEqual(parallel_tests.bound(32, 32, sample(busy=10.0), self.limits), "most")
        self.assertEqual(parallel_tests.bound(6, 3, sample(busy=10.0), self.limits), "queue")
        self.assertEqual(parallel_tests.bound(6, 6, sample(busy=10.0), self.limits), None)

    def test_without_a_gpu_reading_the_number_does_not_grow(self):
        # On a machine whose GPU the runner cannot read, such as the Mac, it cannot see an overload coming.
        unread = Sample(gpu_busy=0.0, vram_used=0.0, cpu_idle=0.9, kernel_faults=0, gpu_read=False)

        self.assertEqual(parallel_tests.bound(1, 1, unread, self.limits), "no gpu reading")
        self.assertEqual(parallel_tests.next_limit(1, 1, unread, self.limits), 1)


class MachineReadings(unittest.TestCase):
    """Machine: the readings of a machine without the Linux files."""

    def test_a_machine_without_proc_stat_reads_as_idle_cores(self):
        machine = parallel_tests.Machine(proc_stat=Path("/nonexistent/stat"))

        self.assertEqual(machine.sample().cpu_idle, 1.0)


class Memory(unittest.TestCase):
    """operating_limit: the limit at which a run settled, which the next run starts from."""

    def row(self, limit, running, why, base=None, others=0):
        # A trace row: seconds, limit, running, GPU busy, VRAM, idle CPU, kernel faults, bound, the limit before the
        # last raise, the test processes of the other runners.
        return (0.0, limit, running, 80.0, 0.1, 0.5, 0, why, base, others)

    def test_intervals_beside_another_runner_do_not_measure_the_knee(self):
        # Beside another runner, the GPU fills at fewer processes of this one: that is the other's load, not the knee.
        rows = [self.row(6, 6, "gpu busy", others=10), self.row(12, 12, "gpu busy", 8)]

        self.assertEqual(parallel_tests.operating_limit(rows), 8)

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


class Shares(unittest.TestCase):
    """fair_cap and updated_knee: how runners at the same time split the knee of the GPU, and when a run changes it."""

    def test_a_lone_runner_may_use_the_whole_knee(self):
        self.assertEqual(parallel_tests.fair_cap(20, []), 20)

    def test_two_busy_runners_share_the_knee_equally(self):
        self.assertEqual(parallel_tests.fair_cap(20, [20]), 10)

    def test_a_runner_may_use_what_the_others_leave_unused(self):
        # A hook that runs one test class needs one process, and the full suite beside it gets the rest.
        self.assertEqual(parallel_tests.fair_cap(20, [1]), 19)

    def test_the_shares_together_stay_within_the_knee(self):
        self.assertLessEqual(3 * parallel_tests.fair_cap(20, [20, 20]), 20)

    def test_every_runner_keeps_at_least_one_process(self):
        self.assertEqual(parallel_tests.fair_cap(2, [5, 5, 5]), 1)

    def test_a_run_alone_starts_a_quarter_below_the_knee(self):
        self.assertEqual(parallel_tests.first_limits(knee=12, start=4, most=32, others=[], gpu_read=True), (9, 9))

    def test_a_run_without_a_knee_starts_at_the_start_option(self):
        self.assertEqual(parallel_tests.first_limits(knee=None, start=4, most=32, others=[], gpu_read=True), (4, 4))

    def test_a_run_beside_another_starts_at_its_share_but_plans_for_running_alone(self):
        # The batches stay the same whoever else runs, so that the plan of a run does not depend on the others.
        self.assertEqual(parallel_tests.first_limits(knee=12, start=4, most=32, others=[12], gpu_read=True), (9, 6))

    def test_the_most_caps_the_start(self):
        self.assertEqual(parallel_tests.first_limits(knee=100, start=4, most=8, others=[], gpu_read=True), (8, 8))

    def test_a_run_on_a_machine_without_a_gpu_reading_runs_one_process(self):
        self.assertEqual(parallel_tests.first_limits(knee=12, start=4, most=32, others=[], gpu_read=False), (1, 1))

    def test_the_first_measured_knee_is_remembered(self):
        self.assertEqual(parallel_tests.updated_knee(None, 12), 12)

    def test_a_measured_knee_close_to_the_remembered_one_keeps_the_remembered_one(self):
        # Runs differ by a few processes from noise alone, and a knee that moves with every run moves the start too.
        self.assertEqual(parallel_tests.updated_knee(20, 18), 20)
        self.assertEqual(parallel_tests.updated_knee(20, 23), 20)
        # Exactly a fifth away still counts as close.
        self.assertEqual(parallel_tests.updated_knee(20, 16), 20)
        self.assertEqual(parallel_tests.updated_knee(20, 24), 20)

    def test_a_clearly_different_measured_knee_replaces_the_remembered_one(self):
        # A much heavier suite or a driver change moves the knee for good.
        self.assertEqual(parallel_tests.updated_knee(20, 15), 15)
        self.assertEqual(parallel_tests.updated_knee(20, 26), 26)

    def test_a_run_that_measured_no_knee_keeps_the_remembered_one(self):
        self.assertEqual(parallel_tests.updated_knee(20, None), 20)


class Records(unittest.TestCase):
    """Runners: the record of each runner's running test processes, in a folder next to the GPU lock."""

    def setUp(self):
        self.folder = tempfile.TemporaryDirectory()
        self.addCleanup(self.folder.cleanup)
        self.path = Path(self.folder.name) / "runners"
        self.other = subprocess.Popen(["sleep", "60"])
        self.addCleanup(self.other.wait)
        self.addCleanup(self.other.kill)

    def test_a_runner_sees_the_counts_that_the_other_live_runners_publish(self):
        parallel_tests.Runners(self.path, pid=self.other.pid).publish(7)

        self.assertEqual(parallel_tests.Runners(self.path).others(), [7])

    def test_a_runner_does_not_count_itself(self):
        me = parallel_tests.Runners(self.path)
        me.publish(7)

        self.assertEqual(me.others(), [])

    def test_the_record_of_a_runner_that_died_without_leaving_drops_out_of_the_count(self):
        dead = subprocess.Popen(["true"])
        parallel_tests.Runners(self.path, pid=dead.pid).publish(7)
        dead.wait()

        self.assertEqual(parallel_tests.Runners(self.path).others(), [])
        self.assertFalse((self.path / str(dead.pid)).exists())

    def test_a_record_whose_pid_now_belongs_to_another_process_drops_out_of_the_count(self):
        # The kernel reuses pids, so the record holds its process's start time too.
        self.path.mkdir()
        (self.path / str(self.other.pid)).write_text("1 7\n")

        self.assertEqual(parallel_tests.Runners(self.path).others(), [])

    def test_a_runner_that_leaves_takes_its_record_away(self):
        other = parallel_tests.Runners(self.path, pid=self.other.pid)
        other.publish(7)

        other.leave()

        self.assertEqual(parallel_tests.Runners(self.path).others(), [])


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
        self.assertIsNone(parallel_tests.times_path(Path(self.folder.name) / "bin" / "Checked" / "net11.0" / "T"))

    def test_a_stamp_without_its_git_folder_has_no_record(self):
        build = Path(self.folder.name) / "bin" / "Checked" / "net11.0"
        build.mkdir(parents=True)
        (build / "code-tree.txt").write_text("abc123\n")

        self.assertIsNone(parallel_tests.record_of(build / "T"))


FAKE_RUNNER = textwrap.dedent("""\
    #!/usr/bin/env bash
    # A fake xUnit v3 test executable: -list classes/json lists A, B, C, Fails, or FAKE_LIST. A run writes one
    # passing test per class named with -class, a failing one for the class Fails, and exits with code 134 after a
    # passing test for the class ExitsBadly. It sleeps FAKE_SLEEP seconds first. It logs each run's classes and its
    # variable, and its pid.
    all='["A","B","C","Fails"]'
    if [ "$1" = -list ]; then echo "${FAKE_LIST-$all}"; exit 0; fi
    echo $$ >> "$(dirname "$0")/pids.log"
    sleep "${FAKE_SLEEP-0}"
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
    [[ " ${classes[*]} " == *" ExitsBadly "* ]] && exit 134
    exit $fail
    """)


class WholeRun(unittest.TestCase):
    """main: a whole run of a fake test executable, on a fake GPU that reads idle and with the most processes of a
    4-core machine, so that the run does not depend on the machine's own GPU or cores."""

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
        # A DRM card as amdgpu shows it: idle, with 16 GiB of VRAM and none of it used.
        self.drm = Path(self.folder.name) / "drm"
        card = self.drm / "card0" / "device"
        card.mkdir(parents=True)
        (card / "gpu_busy_percent").write_text("0\n")
        (card / "mem_info_vram_total").write_text(f"{16 << 30}\n")
        (card / "mem_info_vram_used").write_text("0\n")

    def tearDown(self):
        self.folder.cleanup()

    def command(self, *args, **variables):
        # The runner takes the GPU lock through tools/gpu-lock.sh, here at paths of the test's own.
        env = {k: v for k, v in os.environ.items() if k != "TERTIUS_GPU_LOCK_HELD"}
        env.update(TERTIUS_GPU_LOCK=str(self.lock), TERTIUS_GPU_QUEUE=str(Path(self.folder.name) / "queue"),
                   TERTIUS_DRM_ROOT=str(self.drm))
        env.update(variables)
        # The runner's default --most is the machine's core count. The tests give it the 4 cores of a CI runner, and a
        # test that needs more says so in its own arguments, which come later and win.
        return [sys.executable, "-I", str(Path(__file__).with_name("parallel_tests.py")), str(self.exe),
                "--out", str(self.out), "--most", "4", *args], env

    @property
    def lock(self):
        return Path(self.folder.name) / "lock"

    def run_tool(self, *args, **variables):
        command, env = self.command(*args, **variables)
        return subprocess.run(command, capture_output=True, text=True, env=env, timeout=60)

    def test_a_run_that_leaves_out_a_class_passes_without_writing_the_record(self):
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

    def test_a_run_starts_a_quarter_below_the_knee_that_the_machine_remembers(self):
        # A run cannot see the GPU full at fewer processes than it started with, so it starts below the knee, and the
        # remembered knee can fall as well as rise. The knee belongs to the GPU, so it lies next to the GPU lock and
        # every worktree uses it.
        Path(f"{self.lock}.knee").write_text("12\n")

        done = self.run_tool("--class", "A", "--most", "16")

        self.assertIn("starting with 9 at once", done.stdout)

    def test_a_run_beside_another_runner_starts_with_its_share_of_the_knee(self):
        other = subprocess.Popen(["sleep", "60"])
        self.addCleanup(other.wait)
        self.addCleanup(other.kill)
        Path(f"{self.lock}.knee").write_text("12\n")
        parallel_tests.Runners(Path(f"{self.lock}.runners"), pid=other.pid).publish(12)
        classes = [f"C{i}" for i in range(40)]

        done = self.run_tool("--most", "16", FAKE_LIST=json.dumps(classes))

        self.assertIn("starting with 6 at once", done.stdout)
        # The batches follow the start alone, 3 for each of 9 processes, so that the plan does not depend on the others.
        self.assertIn("40 classes in 27 processes", done.stdout)

    def test_a_damaged_memory_of_class_times_does_not_stop_the_run(self):
        # A write that a full disk or a signal cut short leaves a file that is not JSON.
        memory = self.git / "tertius-test-times" / "Checked" / "Fake.Tests.json"
        memory.parent.mkdir(parents=True)
        memory.write_text('{"classes": {"A": 1.')

        done = self.run_tool("--class", "A")

        self.assertEqual(done.returncode, 0, done.stdout + done.stderr)

    def test_a_machine_whose_gpu_it_cannot_read_runs_one_process(self):
        # The Mac and a CI runner have no DRM card that reports its busy share, so the runner cannot see an overload
        # coming, whatever knee the machine remembers.
        Path(f"{self.lock}.knee").write_text("12\n")
        no_card = Path(self.folder.name) / "no-drm"
        no_card.mkdir()

        done = self.run_tool("--class", "A", TERTIUS_DRM_ROOT=str(no_card))

        self.assertIn("starting with 1 at once", done.stdout)

    def test_a_damaged_knee_does_not_stop_the_run(self):
        Path(f"{self.lock}.knee").write_text("twelve\n")

        done = self.run_tool("--class", "A", "--start", "3")

        self.assertEqual(done.returncode, 0, done.stdout + done.stderr)
        self.assertIn("starting with 3 at once", done.stdout)

    def test_a_run_leaves_no_record_of_itself(self):
        self.run_tool("--class", "A")

        runners = Path(f"{self.lock}.runners")
        self.assertEqual(list(runners.iterdir()) if runners.exists() else [], [])

    def test_a_process_that_ends_with_an_error_after_passing_tests_fails_the_run(self):
        # A crash in the shared device's end, for example, comes after every test passed.
        done = self.run_tool("--class", "A", "--class", "ExitsBadly", FAKE_LIST='["A","ExitsBadly"]')

        self.assertEqual(done.returncode, 1)
        self.assertIn("exited with code 134", done.stdout)

    def test_a_run_longer_than_a_control_interval_writes_a_trace_row_for_each_interval(self):
        done = self.run_tool("--class", "A", "--interval", "0.3", "--settle", "0", FAKE_SLEEP="1.5")

        self.assertEqual(done.returncode, 0, done.stdout + done.stderr)
        rows = (self.out / "trace.csv").read_text().splitlines()[1:]
        self.assertGreaterEqual(len(rows), 3)
        self.assertTrue(all(len(row.split(",")) == 10 for row in rows))

    def test_a_filtered_run_keeps_the_class_times_of_the_last_full_run(self):
        # A run of a few classes knows only their times. Its record would make the next full run plan the other
        # classes blind, and its knee comes from a run too small to fill the GPU.
        memory = self.git / "tertius-test-times" / "Checked" / "Fake.Tests.json"
        memory.parent.mkdir(parents=True)
        memory.write_text('{"classes": {"A": 1.0, "B": 2.0, "C": 3.0}, "limit": 12}')

        done = self.run_tool("--class", "A")

        self.assertEqual(done.returncode, 0, done.stdout + done.stderr)
        self.assertEqual(memory.read_text(), '{"classes": {"A": 1.0, "B": 2.0, "C": 3.0}, "limit": 12}')

    def test_the_runner_joins_beside_three_other_shared_runs(self):
        # The runner takes the cap of GpuTestLock, so it joins beside other test runs as a plain dotnet test does,
        # not the helper's default cap of three.
        holder = subprocess.Popen(["sleep", "60"])
        self.addCleanup(holder.wait)
        self.addCleanup(holder.kill)
        start = " ".join(subprocess.run(["ps", "-o", "lstart=", "-p", str(holder.pid)], capture_output=True, text=True,
                                        env={**os.environ, "TZ": "UTC0", "LC_ALL": "C"}).stdout.split())
        (self.lock / "shared").mkdir(parents=True)
        for i in range(3):
            (self.lock / "shared" / f"000000000000000{i}-{holder.pid}").write_text(
                f"pid={holder.pid}\nstart={start}\ntoken=other-{i}\nlabel=another test run\n")
        command, env = self.command("--class", "A")
        env.pop("TERTIUS_GPU_SHARED_CAP", None)
        # The output goes to a file: the lock's waiter runs in a session of its own and would hold a pipe open.
        with open(Path(self.folder.name) / "runner.log", "w") as log:
            runner = subprocess.Popen(command, env=env, stdout=log, stderr=subprocess.STDOUT)
            try:
                runner.wait(timeout=20)
            except subprocess.TimeoutExpired:
                # The runner passes the signal on to the lock's waiter.
                runner.terminate()
                runner.wait(timeout=10)
                self.fail("the runner waited behind three shared runs")

        self.assertEqual(runner.returncode, 0, (Path(self.folder.name) / "runner.log").read_text())

    def test_a_signal_ends_the_test_processes_and_frees_the_gpu_lock(self):
        command, env = self.command("--class", "A", FAKE_SLEEP="30")
        runner = subprocess.Popen(command, env=env, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
        pids = self.build / "pids.log"
        for _ in range(100):
            if pids.is_file() and pids.read_text().strip():
                break
            time.sleep(0.1)
        child = int(pids.read_text().split()[0])

        runner.send_signal(signal.SIGTERM)
        runner.wait(timeout=10)
        for _ in range(50):
            if not self.alive(child) and not self.lock.exists():
                break
            time.sleep(0.1)

        self.assertFalse(self.alive(child), "the test process outlived the runner")
        self.assertFalse(self.lock.exists(), "the runner left the GPU lock held")

    @staticmethod
    def alive(pid):
        try:
            os.kill(pid, 0)
        except ProcessLookupError:
            return False
        state = Path(f"/proc/{pid}/stat")
        return not (state.is_file() and state.read_text().split()[2] == "Z")

    def test_a_program_that_is_not_executable_is_a_wrong_argument(self):
        self.exe.chmod(0o644)

        self.assertEqual(self.run_tool().returncode, 2)

    def test_a_program_without_a_class_list_fails_the_run(self):
        done = self.run_tool(FAKE_LIST="no list")

        self.assertEqual(done.returncode, 1)
        self.assertIn("no class list", done.stdout + done.stderr)

    def test_a_run_without_a_memory_starts_at_the_start_option(self):
        done = self.run_tool("--class", "A", "--start", "2")

        self.assertIn("starting with 2 at once", done.stdout)


class ScriptedMachine:
    """A Machine whose samples are a script of GPU busy shares, the last one repeated, with free VRAM and idle cores."""

    script = [50.0]

    @staticmethod
    def card_path():
        return Path("/scripted")

    def __init__(self):
        self.left = list(self.script)

    def tick(self):
        pass

    def sample(self):
        busy = self.left.pop(0) if len(self.left) > 1 else self.left[0]
        return sample(busy=busy, vram=0.0, idle=0.9)


class ScriptedRunners:
    """A Runners whose other runners follow a script: one list of their process counts per control interval, the last
    one repeated."""

    def __init__(self, script):
        self.left_script = list(script)
        self.published = []
        self.left = False

    def publish(self, running):
        self.published.append(running)

    def others(self):
        return self.left_script.pop(0) if len(self.left_script) > 1 else self.left_script[0]

    def leave(self):
        self.left = True


class ControlLoop(unittest.TestCase):
    """run: the limit of test processes over a run, against a scripted GPU."""

    def setUp(self):
        self.folder = tempfile.TemporaryDirectory()
        self.addCleanup(self.folder.cleanup)
        self.exe = Path(self.folder.name) / "Fake.Tests"
        self.exe.write_text(FAKE_RUNNER)
        self.exe.chmod(self.exe.stat().st_mode | stat.S_IXUSR)
        self.machine = parallel_tests.Machine
        self.addCleanup(setattr, parallel_tests, "Machine", self.machine)
        parallel_tests.Machine = ScriptedMachine
        os.environ["FAKE_SLEEP"] = "0.5"
        self.addCleanup(os.environ.pop, "FAKE_SLEEP")

    def run_batches(self, script, settle, runners=None, knee=None, start=2, count=8):
        ScriptedMachine.script = script
        batches = [parallel_tests.Batch(["A"], 1.0) for _ in range(count)]
        _, rows = parallel_tests.run(self.exe, batches, Path(self.folder.name),
                                     parallel_tests.Limits(start=start, most=8), interval=0.2, settle=settle,
                                     runners=runners, knee=knee)
        return rows

    def test_a_running_runner_starts_no_process_above_its_share_when_another_runner_comes(self):
        # Another runner arrives after the third interval with 8 processes: the knee of 8 splits into 4 each.
        rows = self.run_batches([50.0], settle=0, runners=ScriptedRunners([[]] * 3 + [[8]]), knee=8, start=8,
                                count=24)

        beside = [row for row in rows if row[9] == 8]
        self.assertTrue(beside)
        self.assertLessEqual(max(row[1] for row in beside[1:]), 4)
        self.assertIn("share", {row[7] for row in beside})

    def test_a_runner_grows_back_when_the_other_runner_leaves(self):
        rows = self.run_batches([50.0], settle=0, runners=ScriptedRunners([[8]] * 3 + [[]]), knee=8, start=4,
                                count=24)

        self.assertGreater(max(row[1] for row in rows if row[9] == 0), 4)

    def test_a_full_run_that_measures_a_knee_remembers_it_next_to_the_gpu_lock(self):
        # The first interval leaves room, the raise after it fills the GPU: the knee is the first limit, 4.
        ScriptedMachine.script = [10.0, 95.0]
        lock = Path(self.folder.name) / "lock"
        os.environ.update(TERTIUS_GPU_LOCK_HELD="shared", TERTIUS_GPU_LOCK=str(lock),
                          FAKE_LIST=json.dumps([f"C{i}" for i in range(16)]))
        for name in ("TERTIUS_GPU_LOCK_HELD", "TERTIUS_GPU_LOCK", "FAKE_LIST"):
            self.addCleanup(os.environ.pop, name)

        with contextlib.redirect_stdout(io.StringIO()):
            code = parallel_tests.main([str(self.exe), "--out", str(Path(self.folder.name) / "out"), "--interval",
                                        "0.2", "--settle", "0"])

        self.assertEqual(code, 0)
        self.assertEqual(Path(f"{lock}.knee").read_text(), "4\n")

    def test_a_full_run_with_a_failed_test_remembers_no_knee(self):
        # A failed test can come from an overloaded GPU, so the run's knee is not trusted.
        ScriptedMachine.script = [10.0, 95.0]
        lock = Path(self.folder.name) / "lock"
        os.environ.update(TERTIUS_GPU_LOCK_HELD="shared", TERTIUS_GPU_LOCK=str(lock),
                          FAKE_LIST=json.dumps([f"C{i}" for i in range(15)] + ["Fails"]))
        for name in ("TERTIUS_GPU_LOCK_HELD", "TERTIUS_GPU_LOCK", "FAKE_LIST"):
            self.addCleanup(os.environ.pop, name)

        with contextlib.redirect_stdout(io.StringIO()):
            code = parallel_tests.main([str(self.exe), "--out", str(Path(self.folder.name) / "out"), "--interval",
                                        "0.2", "--settle", "0"])

        self.assertEqual(code, 1)
        self.assertFalse(Path(f"{lock}.knee").exists())

    def test_a_runner_publishes_its_running_processes_and_leaves_at_the_end(self):
        runners = ScriptedRunners([[]])

        self.run_batches([50.0], settle=0, runners=runners, knee=8, start=2, count=4)

        self.assertIn(2, runners.published)
        self.assertTrue(runners.left)

    def test_the_knee_is_the_limit_before_the_raise_that_filled_the_gpu(self):
        # The raise from 2 processes filled the GPU, so 2 were enough, and the next run starts from 2, not from the
        # count that only waited for the GPU.
        rows = self.run_batches([10.0, 95.0], settle=0)

        self.assertEqual(parallel_tests.operating_limit(rows), 2)

    def test_a_raise_waits_until_the_processes_of_the_last_raise_have_warmed_up(self):
        # A new process loads the GPU only after its start-up, so a sample before that would ask for still more.
        rows = self.run_batches([10.0], settle=60)

        self.assertEqual({row[1] for row in rows}, {2})
        self.assertIn("warm-up", {row[7] for row in rows})


if __name__ == "__main__":
    unittest.main()
