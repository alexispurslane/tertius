#!/usr/bin/env python3
"""Tool code (tools/README.md, "Parallel test runs"). Runs the test classes of one xUnit v3 test executable in many
test processes at once, and lets the machine choose how many:

    nix develop --command python3 -I tools/parallel_tests.py tests/Tertius.Rendering.Tests/bin/Checked/net11.0/Tertius.Rendering.Tests
    ... [--out <dir>] [--class <pattern>]... [--class- <pattern>]... [--start <n>] [--most <n>] [--batches <n>]

The model:

- A batch is a list of test classes that one test process runs, through the executable's own runner (-class ...
  -result-xml <file>). Inside a process, xUnit runs the GPU collection's classes one after the other on one shared
  device (tests/Tertius.Rendering.Tests/SharedGpuDevice.cs). The processes run side by side. plan() cuts the classes
  into --batches batches per process of the first limit, balanced by the class times of the last full run, and the
  longest batch starts first. A fixed number of batches keeps a loaded run, whose classes take longer, from planning
  more processes for the next run.
- The limit is the number of test processes that may run at once. Every control interval, the runner samples the GPU's
  busy share, its VRAM use, the share of idle CPU time and the kernel log. next_limit() raises the limit while every
  slot is in use, the GPU is below its busy target over the last two intervals, the last raise added to the GPU's busy
  share, the CPU has idle time and VRAM has room:
  to the number of processes that would keep the GPU at its target if each kept it as busy as the running ones do, by
  at least one, at most to twice the limit, and at most to the processes that the free VRAM holds. It lowers the limit by one above the GPU's high mark or VRAM's, and halves it on an amdgpu fault in
  the kernel log. A lower limit stops no process: the runner starts no new one until fewer than the limit run. So the
  GPU and the cores set the number of processes, not a constant. On a machine whose GPU it cannot read, such as the
  Mac, the runner cannot see an overload coming, so it runs one process.
- The knee is the limit at which the GPU first stopped the growth in a run alone (operating_limit()). It belongs to the
  GPU, so the machine remembers one knee for every worktree, next to the GPU lock (<lock>.knee). A run starts a quarter
  below it, or with --start before the first knee. A full run that passes and measures a knee more than a fifth away
  from the remembered one replaces it (updated_knee()).
- Runners at the same time share the knee. Each one keeps a record of its running test processes in the folder
  <lock>.runners (Runners), and starts no process above its share: an equal part of the knee, or more when the others
  run fewer than theirs (fair_cap()). A record whose process is gone drops out of the count.
- The run holds the GPU lock in its shared mode once (tools/gpu-lock.sh) and marks it as held for its test processes,
  so that their GpuTestLock fixtures take nothing.

After the run, the runner merges the result files, prints the failed tests and a summary, and writes trace.csv (one
row per control interval) and each batch's log into --out. A passed run of every class records its class times in
<git folder>/tertius-test-times/<configuration>/<executable>.json for the next run's batches. It also settles the test
record of the pre-commit hook (tools/Tertius.TestRecord): a passed run writes the code hash of the build's stamp, and a
failed test deletes the record. The exit code is 0 when every test passed, 1 when a test failed or a process ended
without its result file, 2 for a wrong argument, and 8 when no class matches the filters, as dotnet test gives when no
test ran.
"""

import argparse
import fnmatch
import json
import math
import os
import re
import signal
import statistics
import subprocess
import sys
import tempfile
import time
import xml.etree.ElementTree as ET
from dataclasses import dataclass, field
from pathlib import Path

HERE = Path(__file__).resolve().parent

# The lock's cap for the runner: the cap of GpuTestLock (tests/Tertius.Testing/GpuTestLock.cs), so that a runner joins
# beside other test runs as a plain dotnet test does.
SHARED_CAP = "16"

# Kernel log lines of an overloaded or failing GPU.
KERNEL_FAULT = re.compile(r"amdgpu.*(timeout|reset|hang|fault|GPU recovery|lost)", re.IGNORECASE)


@dataclass
class Batch:
    classes: list
    estimate: float


@dataclass(frozen=True)
class Sample:
    """The machine over one control interval: the GPU's busy share in percent, the used share of VRAM (0 to 1), the
    idle share of all CPU time (0 to 1), the number of new GPU faults in the kernel log, and whether the runner could
    read the GPU at all."""

    gpu_busy: float
    vram_used: float
    cpu_idle: float
    kernel_faults: int
    gpu_read: bool = True


@dataclass(frozen=True)
class Limits:
    """The rule of next_limit(): the first limit, the highest limit, the GPU busy share in percent that the runner
    fills up to, the busy share above which it backs off, the VRAM share above which it backs off, the idle CPU share
    below which it stops adding processes, and the points of GPU busy share that a raise must add for the next one."""

    start: int
    most: int
    busy_target: float = 90.0
    busy_high: float = 97.0
    vram_high: float = 0.85
    cpu_idle_low: float = 0.05
    min_gain: float = 5.0


@dataclass
class Result:
    """One batch's result file: counts, the summed test time of each class in seconds, each test's time, and one
    text per failed test or error: its name on the first line, then its message. log is the batch's output."""

    passed: int = 0
    failed: int = 0
    skipped: int = 0
    class_times: dict = field(default_factory=dict)
    test_times: list = field(default_factory=list)
    failures: list = field(default_factory=list)
    log: Path = None


def plan(classes, times, count):
    """The classes in count batches, or one batch per class when there are fewer, the longest batch first. A class
    without a time in times counts as the median of the known times, or 1 s without any. Each class, the longest first,
    joins the batch with the least time so far (the longest-processing-time rule), so the batches come out about equal
    and a class longer than a fair share stays alone. Only the ratios of the times matter: a run under load records
    every class slower, and its next plan has as many batches."""
    known = [times[c] for c in classes if c in times]
    default = statistics.median(known) if known else 1.0
    ordered = sorted(classes, key=lambda c: (-times.get(c, default), c))
    batches = [Batch([], 0.0) for _ in range(max(1, min(count, len(classes))))]
    for c in ordered:
        batch = min(batches, key=lambda b: b.estimate)
        batch.classes.append(c)
        batch.estimate += times.get(c, default)
    batches.sort(key=lambda b: -b.estimate)
    return batches


def bound(limit, running, s, limits, before=None):
    """What keeps the limit from growing now, or None when nothing does: "queue" when a slot is free, "vram", "gpu busy",
    "no gain", "cpu", "most" or "no gpu reading". before is the GPU busy share in the interval before the last raise, or
    None before the first raise. A raise that added less than limits.min_gain points to it shows that the GPU takes no
    more work: the processes that it added only wait for the GPU, and they slow the others down."""
    if running < limit:
        return "queue"
    if not s.gpu_read:
        return "no gpu reading"
    if vram_room(running, s, limits) < 1:
        return "vram"
    if s.gpu_busy >= limits.busy_target:
        return "gpu busy"
    if before is not None and s.gpu_busy < before + limits.min_gain:
        return "no gain"
    if s.cpu_idle < limits.cpu_idle_low:
        return "cpu"
    if limit >= limits.most:
        return "most"
    return None


def vram_room(running, s, limits):
    """How many more processes fit below the VRAM mark, if each uses as much VRAM as the running ones do on average.
    The used VRAM includes other programs' share, so the estimate errs on the side of fewer processes."""
    if s.vram_used > limits.vram_high:
        return 0
    if running == 0 or s.vram_used <= 0:
        return limits.most
    return math.floor((limits.vram_high - s.vram_used) / (s.vram_used / running))


def next_limit(limit, running, s, limits, before=None):
    """The limit after the sample s, with running processes under the limit limit, and the GPU busy share before
    before the last raise (bound())."""
    if s.kernel_faults > 0:
        return max(1, limit // 2)
    if s.gpu_busy > limits.busy_high or s.vram_used > limits.vram_high:
        return max(1, limit - 1)
    if bound(limit, running, s, limits, before) is not None:
        return limit
    # The processes that would keep the GPU at its target, if each one keeps it as busy as the running ones do now.
    fill = math.ceil(running * limits.busy_target / max(s.gpu_busy, 1.0))
    return min(limits.most, 2 * limit, running + vram_room(running, s, limits), max(limit + 1, fill))


def fair_cap(knee, others):
    """The most test processes that a runner may run beside other runners with the running counts others: an equal part
    of the knee, at least one, or what the others leave of the knee when that is more."""
    return max(max(1, knee // (len(others) + 1)), knee - sum(others))


# The part of the remembered knee by which a measured knee must differ to replace it.
KNEE_CHANGE = 0.2


def updated_knee(remembered, measured):
    """The knee to remember after a full run alone that measured the knee measured, or None: the measured one when no
    knee is remembered or it differs by more than KNEE_CHANGE of the remembered one, and the remembered one otherwise,
    so that the noise of a few processes between runs does not move the start of every run."""
    if measured is None:
        return remembered
    if remembered is None or abs(measured - remembered) > KNEE_CHANGE * remembered:
        return measured
    return remembered


def first_limits(knee, start, most, others, gpu_read):
    """The first limit of a run alone and the first limit of this run, beside other runners with the running counts
    others. A run starts a quarter below the knee, because it cannot see the GPU full at fewer processes than it starts
    with, or at start without a knee. The plan of batches follows the first limit alone, so that it does not depend on
    who else runs."""
    if not gpu_read:
        return 1, 1
    alone = max(1, min(math.floor(0.75 * knee) if knee else start, most))
    return alone, max(1, min(alone, fair_cap(knee or most, others)))


def start_of(pid):
    """The start time of the process pid as text, or None when no such process runs. It reads /proc, or asks ps on a
    machine without it."""
    try:
        # The fields after the command's closing parenthesis start at field 3, so field 22, the start time, is the 20th.
        return Path(f"/proc/{pid}/stat").read_text().rsplit(")", 1)[1].split()[19]
    except FileNotFoundError:
        if Path("/proc/self/stat").exists():
            return None
    except (OSError, IndexError):
        return None
    started = subprocess.run(["ps", "-o", "lstart=", "-p", str(pid)], capture_output=True, text=True).stdout
    return "_".join(started.split()) or None


class Runners:
    """The records of the runners that run tests on the GPU now, in one folder next to the GPU lock: one file per runner,
    named by its pid, with its start time and its count of running test processes. A record whose process is gone, or
    whose pid now belongs to another process, does not count, so a runner that dies without leaving drops out."""

    def __init__(self, folder, pid=None):
        self.folder = Path(folder)
        self.pid = pid or os.getpid()
        self.start = start_of(self.pid)
        self.written = None

    def publish(self, running):
        """Writes this runner's count of running test processes, when it changed."""
        if running == self.written:
            return
        self.folder.mkdir(parents=True, exist_ok=True)
        temporary = self.folder / f".{self.pid}.tmp"
        temporary.write_text(f"{self.start} {running}\n")
        temporary.replace(self.folder / str(self.pid))
        self.written = running

    def others(self):
        """The counts of running test processes of the other live runners. It deletes the records of dead ones."""
        try:
            entries = list(self.folder.iterdir())
        except OSError:
            # No runner has written a record yet.
            return []
        counts = []
        for entry in entries:
            if not entry.name.isdigit() or int(entry.name) == self.pid:
                continue
            try:
                started, running = entry.read_text().split()
                count = int(running)
            except (OSError, ValueError):
                # Another runner removed the record while this one read the folder.
                continue
            if start_of(int(entry.name)) != started:
                entry.unlink(missing_ok=True)
                continue
            counts.append(count)
        return counts

    def leave(self):
        (self.folder / str(self.pid)).unlink(missing_ok=True)


def read_result(path):
    """The Result of the xUnit result file path. A missing or unreadable file is one failure."""
    result = Result()
    try:
        root = ET.parse(path).getroot()
    except (OSError, ET.ParseError) as error:
        result.failed = 1
        result.failures.append(f"no result file {path}\n{error}")
        return result
    for test in root.iter("test"):
        name = test.get("name", "?")
        seconds = float(test.get("time", "0") or 0)
        kind = test.get("type", name.rsplit(".", 1)[0])
        result.class_times[kind] = result.class_times.get(kind, 0.0) + seconds
        result.test_times.append(seconds)
        outcome = test.get("result")
        if outcome == "Pass":
            result.passed += 1
        elif outcome == "Fail":
            result.failed += 1
            result.failures.append(f"{name}\n{message_of(test)}")
        else:
            result.skipped += 1
    for error in root.iter("error"):
        result.failed += 1
        result.failures.append(f"{error.get('type', 'error')} {error.get('name', '')}\n{message_of(error)}")
    return result


def message_of(element):
    message = element.find("./failure/message")
    return (message.text or "").strip() if message is not None else ""


def record_of(executable):
    """The code hash of the build of executable and the path of its test record, or None for a build without the stamp
    code-tree.txt next to it. The configuration is the name of the folder above the target framework's."""
    stamp = Path(executable).parent / "code-tree.txt"
    if not stamp.is_file():
        return None
    lines = stamp.read_text().splitlines()
    if len(lines) < 2:
        return None
    configuration = Path(executable).parent.parent.name
    return lines[0], Path(lines[1]) / "tertius-tested" / configuration / Path(executable).name


def settle_record(record, tree, passed, failed):
    """The rule of TestRecorder.Settle: a failed test deletes the record, a run with a passed test and no failed one
    writes tree into it, and a run with no test leaves it."""
    record = Path(record)
    if failed > 0:
        record.unlink(missing_ok=True)
    elif passed > 0:
        record.parent.mkdir(parents=True, exist_ok=True)
        temporary = record.with_name(f"{record.name}.{os.getpid()}.tmp")
        temporary.write_text(tree + "\n")
        temporary.replace(record)


def times_path(executable):
    found = record_of(executable)
    if found is None:
        return None
    record = found[1]
    return record.parent.parent.parent / "tertius-test-times" / record.parent.name / f"{record.name}.json"


def read_json(path):
    """The JSON object in the file path, or an empty one when the file is missing or damaged, for example by a write that
    a full disk cut short."""
    try:
        return json.loads(Path(path).read_text())
    except (OSError, ValueError):
        return {}


def read_knee(path):
    """The knee in the file path, or None when the file is missing or damaged."""
    try:
        return max(1, int(Path(path).read_text()))
    except (OSError, ValueError):
        return None


def write_atomically(path, text):
    """Writes text to path through a temporary file, so that a reader sees the old text or the new one, never a part."""
    path = Path(path)
    path.parent.mkdir(parents=True, exist_ok=True)
    temporary = path.with_name(f"{path.name}.{os.getpid()}.tmp")
    temporary.write_text(text)
    temporary.replace(path)


def wanted(name, include, exclude):
    """True when the class name matches a pattern of include, or include is empty, and no pattern of exclude. A pattern
    also matches the nested classes of the classes that it matches (Outer+Inner)."""

    def matches(patterns):
        return any(fnmatch.fnmatchcase(name, p) or fnmatch.fnmatchcase(name, p + "+*") for p in patterns)

    return (not include or matches(include)) and not matches(exclude)


class Machine:
    """Samples the GPU, the CPU and the kernel log. The GPU is the DRM card with the most VRAM that reports its busy
    share. A machine without one reads as an unread GPU (Sample.gpu_read), and one without /proc/stat as idle cores."""

    def __init__(self, proc_stat=Path("/proc/stat")):
        self.card = self.card_path()
        if self.card is not None:
            self.vram_total = int((self.card / "mem_info_vram_total").read_text())
        self.proc_stat = proc_stat
        self.busy = []
        self.last_busy = None
        self.cpu = self._cpu()
        self.since = time.strftime("%Y-%m-%d %H:%M:%S")
        self.faults_seen = 0

    @staticmethod
    def card_path():
        """The device folder of the DRM card with the most VRAM that reports its busy share, or None. The cards lie in
        /sys/class/drm, or in TERTIUS_DRM_ROOT, which the tests point at a fake card."""
        cards = []
        for busy in Path(os.environ.get("TERTIUS_DRM_ROOT", "/sys/class/drm")).glob("card*/device/gpu_busy_percent"):
            try:
                cards.append((int((busy.parent / "mem_info_vram_total").read_text()), busy.parent))
            except (OSError, ValueError):
                # A card that reports a busy share but no VRAM, such as some integrated GPUs, is not the test GPU.
                pass
        return max(cards)[1] if cards else None

    def _cpu(self):
        try:
            fields = [int(v) for v in self.proc_stat.read_text().split("\n", 1)[0].split()[1:]]
        except OSError:
            # A machine without /proc, such as the Mac.
            return None
        return sum(fields), fields[3] + fields[4]

    def _read(self, name):
        try:
            return int((self.card / name).read_text())
        except (OSError, ValueError, TypeError):
            # A card that is asleep or gone reads as idle, so the runner goes on with the cores alone.
            return 0

    def tick(self):
        """One quick reading of the GPU's busy share, many per control interval."""
        if self.card is not None:
            self.busy.append(self._read("gpu_busy_percent"))

    def faults(self):
        try:
            log = subprocess.run(["journalctl", "-k", "-q", "--no-pager", "--since", self.since],
                                 capture_output=True, text=True, timeout=10).stdout
        except (OSError, subprocess.SubprocessError):
            # A machine without journalctl, or a journal that does not answer, shows no fault.
            return 0
        count = sum(1 for line in log.splitlines() if KERNEL_FAULT.search(line))
        new = count - self.faults_seen
        self.faults_seen = count
        return max(0, new)

    def sample(self):
        """The Sample since the last one."""
        now = self._cpu()
        # Without /proc/stat the cores read as idle, so that only the GPU's bounds hold the limit.
        cpu_idle = 1.0 if now is None or self.cpu is None else (now[1] - self.cpu[1]) / max(1, now[0] - self.cpu[0])
        self.cpu = now
        # The busy share of the last two intervals, because the tests load the GPU in bursts of a few seconds.
        busy = statistics.fmean(self.busy) if self.busy else 0.0
        self.busy = []
        busy, self.last_busy = (busy if self.last_busy is None else (busy + self.last_busy) / 2), busy
        vram = self._read("mem_info_vram_used") / self.vram_total if self.card is not None else 0.0
        return Sample(gpu_busy=busy, vram_used=vram, cpu_idle=cpu_idle, kernel_faults=self.faults(),
                      gpu_read=self.card is not None)


def run(executable, batches, out, limits, interval, settle, runners=None, knee=None):
    """Runs the batches and returns their Results and the trace rows. runners holds the records of the runners at the
    same time (Runners), or is None for a run that shares nothing. knee is the remembered knee that the runners share,
    or None, and then the most stands in for it."""
    machine = Machine()
    queue = list(enumerate(batches))
    running = {}
    results = [None] * len(batches)
    rows = []
    budget = knee or limits.most
    cap = fair_cap(budget, runners.others() if runners else [])
    limit = min(limits.start, cap)
    started = time.monotonic()
    last_raise = started
    before = base = None
    next_sample = started + interval

    def stop_children(*_):
        for process, _ in running.values():
            process.kill()
        sys.exit(130)

    signal.signal(signal.SIGTERM, stop_children)
    signal.signal(signal.SIGINT, stop_children)
    try:
        while queue or running:
            while queue and len(running) < limit:
                number, batch = queue.pop(0)
                command = [str(executable), "-noColor", "-noLogo"]
                for c in batch.classes:
                    command += ["-class", c]
                command += ["-result-xml", str(out / f"batch-{number}.xml")]
                log = open(out / f"batch-{number}.log", "w")
                running[number] = (subprocess.Popen(command, stdout=log, stderr=subprocess.STDOUT,
                                                    stdin=subprocess.DEVNULL), log)
            for number in list(running):
                process, log = running[number]
                if process.poll() is None:
                    continue
                log.close()
                del running[number]
                result = read_result(out / f"batch-{number}.xml")
                if process.returncode != 0 and result.failed == 0:
                    result.failed = 1
                    result.failures.append(f"batch {number} exited with code {process.returncode}")
                result.log = out / f"batch-{number}.log"
                results[number] = result
            if runners:
                runners.publish(len(running))
            time.sleep(0.25)
            machine.tick()
            now = time.monotonic()
            if now < next_sample:
                continue
            next_sample = now + interval
            s = machine.sample()
            others = runners.others() if runners else []
            why = bound(limit, len(running), s, limits, before)
            new = next_limit(limit, len(running), s, limits, before)
            # A raise waits until the last new process has warmed up, so that its load is in the sample.
            if new > limit and now - last_raise < settle:
                new = limit
                why = why or "warm-up"
            # Beside other runners, this one starts no process above its share. It stops none.
            cap = fair_cap(budget, others)
            if new > cap:
                new, why = cap, "share"
            if new > limit:
                last_raise = now
                before, base = s.gpu_busy, limit
            rows.append((round(now - started, 2), limit, len(running), round(s.gpu_busy, 1), round(s.vram_used, 3),
                         round(s.cpu_idle, 3), s.kernel_faults, why or "", base, sum(others)))
            limit = new
    finally:
        if runners:
            runners.leave()
    return results, rows


def summary_of(rows):
    """The highest limit, the mean GPU busy share while every slot was in use, and the bounds by their share of the
    control intervals."""
    if not rows:
        return 0, 0.0, {}
    full = [r[3] for r in rows if r[2] >= r[1]]
    bounds = {}
    for r in rows:
        bounds[r[7] or "growing"] = bounds.get(r[7] or "growing", 0) + 1
    return max(r[1] for r in rows), statistics.fmean(full) if full else 0.0, {
        k: round(v / len(rows), 2) for k, v in sorted(bounds.items(), key=lambda kv: -kv[1])}


def operating_limit(rows):
    """The knee of the GPU, from the first control interval in which the GPU stopped the growth, full ("gpu busy") or
    taking no more work ("no gain"): the limit before the last raise, because the processes of that raise were more
    than enough, or the first limit when no raise came before. None when the queue, the cores, VRAM or the most stopped
    the growth first. The next run starts below it, so that it does not climb from --start again, and a knee below the
    start lets the next start fall. An interval beside another runner measures nothing, because the GPU then fills
    with the other runner's load too."""
    for r in rows:
        if r[9]:
            continue
        if r[7] in ("gpu busy", "no gain"):
            return r[1] if r[8] is None else r[8]
    return None


def print_summary(passed, failed, skipped):
    """The last lines of the output, in the format of dotnet test's summary, which tools/test-all.sh and the pre-commit
    hook read."""
    print(f"  total: {passed + failed + skipped}\n  failed: {failed}\n  succeeded: {passed}\n  skipped: {skipped}",
          flush=True)


def follow(command, env, log):
    """Runs command and copies the lines that it adds to the file log onto stdout while it runs, because the lock's
    helper's command writes its output there. Returns the exit code."""
    log.unlink(missing_ok=True)
    # The helper, the inner runner and the test processes share a process group of their own, so that a signal to this
    # script reaches all of them, and the helper releases the lock.
    process = subprocess.Popen(command, env=env, stdin=subprocess.DEVNULL, start_new_session=True)

    def forward(number, _):
        os.killpg(process.pid, number)

    signal.signal(signal.SIGTERM, forward)
    signal.signal(signal.SIGINT, forward)
    position = 0
    while True:
        done = process.poll() is not None
        if log.is_file():
            with open(log, "rb") as f:
                f.seek(position)
                chunk = f.read()
            end = chunk.rfind(b"\n") + 1 if not done else len(chunk)
            sys.stdout.write(chunk[:end].decode(errors="replace"))
            sys.stdout.flush()
            position += end
        if done:
            return process.returncode
        time.sleep(0.5)


def main(argv):
    parser = argparse.ArgumentParser(description=__doc__.split("\n\n")[0])
    parser.add_argument("executable", type=Path)
    parser.add_argument("--out", type=Path, help="folder for the logs, results and trace (default a new temporary one)")
    parser.add_argument("--class", "--filter-class", dest="include", action="append", default=[],
                        help="run only matching classes")
    parser.add_argument("--class-", "--filter-not-class", dest="exclude", action="append", default=[],
                        help="leave out matching classes")
    parser.add_argument("--minimum-expected-tests", type=int, default=0, help="fail a run of fewer tests")
    parser.add_argument("--start", type=int, default=4,
                        help="the first limit of test processes when no full run has settled one yet")
    parser.add_argument("--most", type=int, default=os.cpu_count() or 4, help="the highest limit")
    parser.add_argument("--batches", type=int, default=3,
                        help="the batches per process of the first limit: more cut the tail, fewer cut the start-up")
    parser.add_argument("--interval", type=float, default=2.0, help="the seconds of one control interval")
    parser.add_argument("--settle", type=float, default=4.0, help="the seconds between two raises of the limit")
    args = parser.parse_args(argv)
    executable = args.executable.resolve()
    if not os.access(executable, os.X_OK):
        print(f"parallel-tests: {executable} is not an executable test program", file=sys.stderr)
        return 2
    out = (args.out or Path(tempfile.mkdtemp(prefix="tertius-parallel-tests."))).resolve()
    out.mkdir(parents=True, exist_ok=True)

    if not os.environ.get("TERTIUS_GPU_LOCK_HELD"):
        # Hold the lock once for the whole run. The helper marks it as held for this script and its test processes.
        env = dict(os.environ)
        env.setdefault("TERTIUS_GPU_SHARED_CAP", SHARED_CAP)
        # The helper writes its own lines into its log, so the run's output goes into a file of its own.
        own = ["bash", "-c", 'exec "$@" > "$0" 2>&1', str(out / "run.log"),
               sys.executable, "-I", str(Path(__file__).resolve()), *argv]
        if args.out is None:
            own += ["--out", str(out)]
        return follow(["bash", str(HERE / "gpu-lock.sh"), "--shared", str(out / "lock.log"), *own], env,
                      out / "run.log")

    listing = subprocess.run([str(executable), "-list", "classes/json", "-noColor"], capture_output=True, text=True)
    try:
        everything = json.loads(listing.stdout[listing.stdout.index("["):])
    except ValueError:
        print(f"parallel-tests: no class list from {executable}:\n{listing.stdout}{listing.stderr}", file=sys.stderr)
        return 1
    classes = [c for c in everything if wanted(c, args.include, args.exclude)]
    if not classes:
        print(f"parallel-tests: no class of {executable.name} matches the filters")
        print_summary(0, 0, 0)
        return 8
    full_run = not args.include and not args.exclude
    # The class times of the last full run that passed, which balance the batches.
    timing = times_path(executable)
    memory = read_json(timing) if timing is not None else {}
    lock = Path(os.environ.get("TERTIUS_GPU_LOCK", "/tmp/tertius-gpu-measure.lock"))
    knee_file = Path(f"{lock}.knee")
    knee = read_knee(knee_file)
    runners = Runners(Path(f"{lock}.runners"))
    others = runners.others()
    alone, start = first_limits(knee=knee, start=args.start, most=max(1, args.most), others=others,
                                gpu_read=Machine.card_path() is not None)
    limits = Limits(start=start, most=max(1, args.most))
    batches = plan(classes, memory.get("classes", {}), args.batches * alone)
    beside = f", beside {sum(others)} test processes of {len(others)} other runners" if others else ""
    print(f"parallel-tests: {executable.name}: {len(classes)} classes in {len(batches)} processes, starting with "
          f"{limits.start} at once{beside}, logs in {out}", flush=True)
    began = time.monotonic()
    results, rows = run(executable, batches, out, limits, args.interval, args.settle, runners=runners, knee=knee)
    wall = time.monotonic() - began

    with open(out / "trace.csv", "w") as trace:
        trace.write("seconds,limit,running,gpu_busy,vram_used,cpu_idle,kernel_faults,bound,limit_before_raise,"
                    "other_runners_processes\n")
        for r in rows:
            trace.write(",".join(str(v) for v in r) + "\n")
    passed = sum(r.passed for r in results)
    failed = sum(r.failed for r in results)
    skipped = sum(r.skipped for r in results)
    for r in results:
        for failure in r.failures:
            name, _, detail = failure.partition("\n")
            print(f"failed {name}")
            for line in detail.splitlines()[:20]:
                print(f"    {line}")
        if r.failures:
            print(f"    log: {r.log}")
    highest, busy, bounds = summary_of(rows)
    print(f"parallel-tests: {executable.name}: total {passed + failed + skipped}, passed {passed}, failed {failed}, "
          f"skipped {skipped}; {wall:.1f} s; up to {highest} processes; GPU busy {busy:.0f}% with every slot in use; "
          f"bounds {bounds}")
    total = passed + failed + skipped
    if total < args.minimum_expected_tests:
        print(f"failed {total} tests ran, fewer than the {args.minimum_expected_tests} expected")
        failed += 1
    print_summary(passed, failed, skipped)

    if full_run and failed == 0:
        if timing is not None:
            new = {}
            for r in results:
                new.update(r.class_times)
            write_atomically(timing, json.dumps({"classes": dict(sorted(new.items()))}, indent=0) + "\n")
        remembered = updated_knee(knee, operating_limit(rows))
        if remembered != knee:
            write_atomically(knee_file, f"{remembered}\n")
    found = record_of(executable)
    if full_run and found is not None:
        settle_record(found[1], found[0], passed=passed, failed=failed)
    return 1 if failed else 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
