#!/usr/bin/env python3
"""Tool code. Runs Stryker.NET on one source project with the configuration that tools/stryker/config.py wrote. It is
the only script that starts Stryker, so that every run takes the machine-wide lock, runs at the lowest priority and
bounds its xunit threads. tools/stryker/changed.py, the official run, calls run_module for each module. Run it by hand
inside the dev shell:

    nix develop --command python3 -I tools/stryker/run.py <module> <out-dir>

<out-dir> holds the stryker-config.json of config.py. Stryker writes its log to <out-dir>/out/logs (the -L flag, because
the progress bar shows only on a terminal) and its JSON report to <out-dir>/out/reports/mutation-report.json. Read the
report with tools/stryker/survivors.py. run.out holds Stryker's output, and processes.log holds the process samples.

The run works in this order:
1. It takes the lock /tmp/tertius-stryker.lock, a folder that os.mkdir makes for one process only, because two Stryker
   runs compete for the CPU and their tests time out. It waits while another run holds the lock.
2. It starts `dotnet tool run dotnet-stryker` in src/Tertius.<module> at nice 20, so that the test hosts inherit the
   lowest priority, with DOTNET_PROCESSOR_COUNT at config.test_threads of the configuration's concurrency. Stryker
   starts each test host as `dotnet <tests>.dll --server`, with no place for an xunit option such as --max-threads, so
   the bound goes through the environment that every host inherits. While Stryker runs, each test project's output
   folder holds an xunit.runner.json with stopOnFail (stop_on_fail), so a test host ends a run at its first failing
   test.
3. Every 15 s, it samples the 1-minute load and the processes of Stryker's process group, with their priority and CPU.
4. With each sample, it makes sure that each test project's copy of the module assembly holds Stryker's helper class
   MutantControl while Stryker's mutants run. Stryker copies its mutated assembly over each copy before the coverage
   capture ("Injected the mutated assembly file into" in its log), and it restores the plain copy about 1 s before its
   "Time Elapsed" line. A copy without the class in two samples in a row of that time shows that a build of this
   worktree replaced the mutated assembly, so the later mutants ran the plain code and can show Survived. The run is
   then not valid.
5. It builds the test projects again in Checked. A Stryker run that ends early, for example on a signal, leaves its
   mutated assembly in their output, and a later `dotnet test --no-build` would run it.
6. It removes the lock, also on a failure, an exception, Ctrl-C, SIGTERM or SIGHUP. It never removes a lock that
   another run holds. If the process that holds the lock is gone, it stops and prints the command that removes the
   lock. It does the same for a lock folder without a complete record whose taker is gone, or, without a claim of its
   taker, that has had no complete record for STALE_SECONDS.

The lock folder holds the holder's record in the format of the GPU lock, and both locks judge it with one liveness rule
(tools/README.md, "The record of a machine lock"). tools/gpu-lock.sh holds the same rule in bash, and
tools/test_gpu_lock.py tests that each lock judges the other's record as the other does. Each lock also writes the same
claim before its mkdir (Lock.acquire), so that a lock without a record names the run that made it (issue #127).
"""

import argparse
import contextlib
import glob
import json
import os
import secrets
import shutil
import signal
import subprocess
import sys
import threading
import time
from pathlib import Path

HERE = Path(__file__).resolve().parent
sys.path.insert(0, str(HERE.parent))
sys.path.insert(0, str(HERE))
import changed_lines  # noqa: E402
import config  # noqa: E402
from processes import Stopped, run_logged, stop_on_signals  # noqa: E402

LOCK_PATH = Path('/tmp/tertius-stryker.lock')
# A run writes its record right after its mkdir. A lock folder without a complete record and without a claim for longer
# is the rest of a run.py from before issue #127 that died at its start, or of a mkdir by hand.
STALE_SECONDS = 60
# The helper class that Stryker compiles into every mutated assembly (Stryker.Core.InjectedHelpers.MutantControl.cs).
STRYKER_MARK = b'MutantControl'
# The log lines of Stryker.NET 5.0.0 that start and end the time in which the mutated assembly is in place.
INJECTED = 'Injected the mutated assembly file into'
ENDED = 'Time Elapsed'


def _say(text):
    print(text, file=sys.stderr, flush=True)


def start_of(pid):
    """The start time of the process pid in UTC, with its spaces squeezed, or '' for a process that does not run or when
    ps fails. TZ and LC_ALL make every run write and compare the same text, also tools/gpu-lock.sh."""
    out = subprocess.run(['ps', '-o', 'lstart=', '-p', str(pid)], env={**os.environ, 'TZ': 'UTC0', 'LC_ALL': 'C'},
                         capture_output=True, text=True, check=False).stdout
    return ' '.join(out.split())


def read_fields(path):
    """The lines key=value of the file path as a dict, complete or not, and an empty dict for no file. It reads them as
    the read of bash does (tools/README.md, "The record of a machine lock"): without NUL bytes, only the lines that end
    with a newline, and each line split at its first =."""
    try:
        text = Path(path).read_bytes().replace(b'\0', b'').decode('utf-8', 'surrogateescape')
    except (FileNotFoundError, NotADirectoryError, IsADirectoryError):
        return {}
    return dict(line.split('=', 1) for line in text.split('\n')[:-1] if '=' in line)


def read_record(folder):
    """The record in the file holder of folder, as read_record_file reads it."""
    return read_record_file(Path(folder) / 'holder')


def read_record_file(path):
    """The record in the file path as a dict of its lines key=value, or None unless it has its pid in ASCII digits, its
    start and its token."""
    record = read_fields(path)
    pid = record.get('pid', '')
    complete = pid.isascii() and pid.isdigit() and record.get('start') and record.get('token')
    return record if complete else None


def gone(pid, start):
    """True when the process pid that started at start is gone: kill -0 finds no such process, or ps gives a start time
    that is not empty and differs. A permission error or an empty answer of ps counts as alive. With an empty start,
    only kill -0 judges."""
    try:
        os.kill(pid, 0)
    except ProcessLookupError:
        return True
    # A pid too large for kill is not "no such process" either, as in bash. Then ps judges, and it gives nothing.
    except (PermissionError, OverflowError):
        pass
    if not start:
        return False
    now = start_of(pid)
    return bool(now) and now != start


def writer_gone(path):
    """True when the writer of the claim at path is gone. The claim's name ends with its writer's ticket, <time>-<pid>.
    A complete record judges by its pid and start. A claim without one judges by the pid in its name and the start in
    the file, if it has one, else by kill -0 alone. A name without a pid in ASCII digits counts as alive.
    tools/gpu-lock.sh has the same rule (writer_gone)."""
    record = read_record_file(path)
    if record:
        return gone(int(record['pid']), record['start'])
    pid = Path(path).name.rsplit('-', 1)[-1]
    return pid.isascii() and pid.isdigit() and gone(int(pid), read_fields(path).get('start', ''))


class Lock:
    """The machine-wide lock of Stryker runs: the folder at path, which os.mkdir makes for one process only. The folder
    holds the holder's record, the file holder (tools/README.md, "The record of a machine lock"). Its label is the
    folder of the run."""

    def __init__(self, path=LOCK_PATH, poll=30, say=_say):
        self.path, self.poll, self.say = Path(path), poll, say
        self.token = f'{os.getpid()}-{secrets.token_hex(8)}'
        # The claim names the run that may make the lock: the file <lock>.take.<ticket> with the run's record. It is
        # there from before the mkdir until the record is in the lock, so a run that dies in between leaves it
        # (tools/README.md, "The record of a machine lock").
        self.claim = self.path.with_name(f'{self.path.name}.take.{time.time_ns() // 1000}-{os.getpid()}')

    def _other_claims(self):
        return [path for path in self.path.parent.glob(f'{glob.escape(self.path.name)}.take.*') if path != self.claim]

    def _takers_gone(self):
        """True when another run's claim is next to the lock and every other run's claim names a run that is gone, and
        the lock is still there without a record and with the same claims after the judgment. A live run can end its
        take, or the lock can go, while the claims are judged."""
        claims = sorted(self._other_claims())
        if not claims or not all(writer_gone(claim) for claim in claims):
            return False
        return self.path.is_dir() and self._holder() is None and sorted(self._other_claims()) == claims

    def _forget_dead_claims(self):
        for claim in self._other_claims():
            if writer_gone(claim):
                claim.unlink(missing_ok=True)

    def _age(self):
        try:
            return time.time() - self.path.stat().st_mtime
        except FileNotFoundError:
            return 0

    def _old_owner(self):
        """The pid in the file owner of a run.py from before ter-s4fg, which writes no record, or None."""
        try:
            return int((self.path / 'owner').read_text().split()[0])
        except (OSError, ValueError, IndexError):
            return None

    def _holder(self):
        """The process that the lock names, as (pid, start, who), or None while the lock names no process. start is ''
        for a run.py from before ter-s4fg, and who describes the holder in a message."""
        record = read_record(self.path)
        if record:
            return int(record['pid']), record['start'], f'{record.get("label", "")} (process {record["pid"]})'
        old = self._old_owner()
        if old is not None:
            return old, '', f'process {old} of a run.py from before ter-s4fg'
        return None

    def _stale(self, holder):
        """Why the lock with the holder of _holder is stale, as a message with the command that removes it, or None
        while a run can hold it."""
        if holder:
            pid, start, who = holder
            if not gone(pid, start):
                return None
            why = f'belongs to {who}, which is gone'
        elif self._takers_gone():
            why = 'has no complete record, and the run that took it is gone: it died between its mkdir and its record'
        elif self._age() > STALE_SECONDS and not self._other_claims():
            why = (f'has had no complete record for {self._age():.0f} s, so no run holds it: a run died at its start, '
                   'or someone made the folder by hand')
        else:
            return None
        return (f'The Stryker lock {self.path} {why}. If no Stryker runs on this machine, remove the lock: '
                f'rm -r {self.path}')

    def held(self):
        """True if this run holds the lock: the record in it holds this run's token."""
        record = read_record(self.path)
        return record is not None and record['token'] == self.token

    def _record(self):
        """This run's record, which its claim and the lock get."""
        start = start_of(os.getpid())
        if not start:
            raise SystemExit(f'ps gives no start time of this process, so no record goes into the Stryker lock '
                             f'{self.path}')
        # A newline in the label would split the record.
        label = os.getcwd().replace('\n', ' ')
        return f'pid={os.getpid()}\nstart={start}\ntoken={self.token}\nlabel={label}\n'

    def acquire(self):
        """Takes the lock. The claim is there only while the mkdir can succeed, as in tools/gpu-lock.sh: the run writes
        it when it finds no lock, and removes it when the mkdir fails."""
        said = None
        record = None
        while True:
            if not os.path.lexists(self.path):
                record = record or self._record()
                self.claim.write_text(record)
                try:
                    os.mkdir(self.path)
                    break
                except FileExistsError:
                    self.claim.unlink()
                except BaseException:
                    self.claim.unlink()
                    raise
            holder = self._holder()
            stale = self._stale(holder)
            if stale:
                raise SystemExit(stale)
            if holder:
                self._forget_dead_claims()
            if said is None or time.monotonic() - said > 300:
                self.say(f'waiting for the Stryker lock {self.path}, held by '
                         f'{holder[2] if holder else "a run that is starting"}')
                said = time.monotonic()
            time.sleep(self.poll)
        try:
            (self.path / 'holder.new').write_text(record)
            os.rename(self.path / 'holder.new', self.path / 'holder')
        except BaseException:
            (self.path / 'holder.new').unlink(missing_ok=True)
            os.rmdir(self.path)
            raise
        finally:
            self.claim.unlink()
        self._forget_dead_claims()

    def release(self):
        """Removes the lock if this run holds it, and leaves it otherwise. The removal renames the lock to a name of
        this run's own first, so that no other run sees a lock that lost its record halfway."""
        if not self.held():
            return
        released = self.path.with_name(f'{self.path.name}.released.{self.token}')
        os.rename(self.path, released)
        shutil.rmtree(released)

    def __enter__(self):
        self.acquire()
        return self

    def __exit__(self, *exception):
        self.release()


def stryker_command(folder):
    """The command that runs Stryker with the configuration in folder: at nice 20, and with DOTNET_PROCESSOR_COUNT at
    config.test_threads of its concurrency, so that the xunit threads of all test hosts together stay within
    config.MAX_TEST_THREADS."""
    concurrency = json.loads((folder / 'stryker-config.json').read_text())['stryker-config']['concurrency']
    return ['nice', '-n', '20', 'env', f'DOTNET_PROCESSOR_COUNT={config.test_threads(concurrency)}',
            'dotnet', 'tool', 'run', 'dotnet-stryker', '--',
            '-f', str(folder / 'stryker-config.json'), '-O', str(folder / 'out'), '-L']


def group_processes(ps_text, group):
    """The processes of the process group in the output of `ps -A -o pid=,pgid=,ni=,pcpu=,command=`, each with its pid,
    nice value, CPU share in percent of one core, and command."""
    out = []
    for line in ps_text.splitlines():
        fields = line.split(None, 4)
        if len(fields) == 5 and fields[1] == str(group):
            out.append({'pid': int(fields[0]), 'nice': int(fields[2]), 'cpu': float(fields[3]), 'command': fields[4]})
    return out


def mutated_phase(log_text):
    """True if the Stryker log text shows that its mutated assembly is in place: after the injection, before the end."""
    return INJECTED in log_text and ENDED not in log_text


def plain_assemblies(paths):
    """The assemblies among paths without Stryker's helper class."""
    return [p for p in paths if STRYKER_MARK not in Path(p).read_bytes()]


def replaced_copies(samples):
    """The copies that a build replaced during a run, from samples: one (in the mutated phase, the set of plain copies)
    per sample. A copy counts when it is plain in two samples in a row of the mutated phase. One plain sample can be
    Stryker's own restore, about 1 s before its end."""
    out, before = set(), set()
    for in_phase, plain in samples:
        now = set(plain) if in_phase else set()
        out |= before & now
        before = now
    return sorted(out)


class Watch:
    """Samples the 1-minute load and the processes of one process group every interval seconds, from start(group) until
    the function that start returns runs. Appends each process sample to log_path. With each sample, it also reads the
    new lines of the Stryker logs in logs and, in the mutated phase, finds the plain ones among the paths that copies()
    returns."""

    def __init__(self, log_path, logs, copies, interval=15):
        self.log_path, self.logs, self.copies, self.interval = log_path, logs, copies, interval
        self.loads, self.hosts, self.copy_samples = [], [], []
        self.marks, self.read = '', {}
        self.stopping = threading.Event()

    def start(self, group):
        self.group = group
        thread = threading.Thread(target=self._sample, daemon=True)
        thread.start()

        def stop():
            self.stopping.set()
            thread.join()
        return stop

    def _sample(self):
        with open(self.log_path, 'a') as log:
            while True:
                self.loads.append(os.getloadavg()[0])
                ps = subprocess.run(['ps', '-A', '-ww', '-o', 'pid=,pgid=,ni=,pcpu=,command='],
                                    capture_output=True, text=True).stdout
                found = group_processes(ps, self.group)
                stamp = time.strftime('%H:%M:%S')
                for p in found:
                    log.write(f'{stamp} load {self.loads[-1]:.1f} pid {p["pid"]} nice {p["nice"]} cpu {p["cpu"]:.0f}% '
                              f'{p["command"][:160]}\n')
                log.flush()
                # The MTP test hosts of Stryker run as `dotnet <tests>.dll --server ...`.
                self.hosts.append([p for p in found if ' --server' in p['command']])
                in_phase = mutated_phase(self._new_marks())
                try:
                    plain = {str(p) for p in plain_assemblies(self.copies())} if in_phase else set()
                except OSError:
                    # A build or Stryker's restore can remove a copy for a moment. The next sample reads it again.
                    plain = set()
                self.copy_samples.append((in_phase, plain))
                if self.stopping.wait(self.interval):
                    return

    def _new_marks(self):
        """The INJECTED and ENDED lines of the Stryker logs so far. Reads only the bytes that are new since the last
        sample."""
        for path in sorted(self.logs.glob('log-*.txt')):
            with open(path, 'rb') as f:
                f.seek(self.read.get(path, 0))
                data = f.read()
            # Read only up to the last complete line, so that a half-written line comes again whole.
            end = data.rfind(b'\n') + 1
            self.read[path] = self.read.get(path, 0) + end
            self.marks += ''.join(line + '\n' for line in data[:end].decode(errors='replace').splitlines()
                                  if INJECTED in line or ENDED in line)
        return self.marks

    def text(self):
        """The load and the test hosts of the samples in one line."""
        load = (f'1-minute load mean {sum(self.loads) / len(self.loads):.1f}, max {max(self.loads):.1f}'
                if self.loads else 'no load samples')
        return f'{load}; {hosts_text(self.hosts)}'


def hosts_text(samples):
    """The test hosts of samples (a list of samples, each a list of group_processes entries) in one line. Stryker starts
    one host per test project at once but runs one at a time, so the CPU of all hosts of one sample together shows the
    thread bound, not their count."""
    hosts = [h for sample in samples for h in sample]
    if not hosts:
        return 'no test host in the samples'
    nice = ', '.join(str(n) for n in sorted({h['nice'] for h in hosts}))
    totals = [sum(h['cpu'] for h in sample) for sample in samples if sample]
    return (f'{max(len(sample) for sample in samples)} test host processes at most, at nice {nice}, together at most '
            f'{max(totals):.0f}% and on mean {sum(totals) / len(totals):.0f}% of one core')


def _test_projects(root, module, folder):
    """The test projects of the configuration in folder, as paths relative to root."""
    project = root / 'src' / f'Tertius.{module}'
    tests = json.loads((folder / 'stryker-config.json').read_text())['stryker-config']['test-projects']
    return [(project / t).resolve().relative_to(root.resolve()) for t in tests]


# The xunit configuration file that a test host reads from its output folder.
XUNIT_CONFIG = 'xunit.runner.json'


@contextlib.contextmanager
def stop_on_fail(folders):
    """While the block runs, each output folder in folders, <project>/bin/<configuration>/<framework>, holds an
    xunit.runner.json with stopOnFail, on top of the settings of the project's own file if it has one. A test host then
    ends a run at its first failing test, so a killed mutant costs the time to its first failure, not the time of all
    its covering tests: Stryker.NET 5.0.0 has no bail of its own under the MTP runner (issue #115). Afterwards each
    folder holds the project's own file, or none if the project has none. The settings come from the project, not from
    the output folder, so a stopOnFail that a killed run left there does not stay. Signals wait during the restore."""
    own = {Path(folder) / XUNIT_CONFIG: Path(folder).parents[2] / XUNIT_CONFIG for folder in folders}
    try:
        for path, source in own.items():
            settings = json.loads(source.read_text()) if source.is_file() else {}
            path.write_text(json.dumps({**settings, 'stopOnFail': True}, indent=1) + '\n')
        yield
    finally:
        held = {signal.SIGINT, signal.SIGTERM, signal.SIGHUP}
        signal.pthread_sigmask(signal.SIG_BLOCK, held)
        try:
            for path, source in own.items():
                if source.is_file():
                    shutil.copyfile(source, path)
                else:
                    path.unlink(missing_ok=True)
        finally:
            signal.pthread_sigmask(signal.SIG_UNBLOCK, held)


def _output_folders(root, tests):
    """The Checked output folders of the test projects, each the folder that holds the project's test assembly."""
    return [p.parent for t in tests for p in (root / t.parent / 'bin' / config.CONFIGURATION).glob(f'*/{t.stem}.dll')]


def _rebuild(root, tests, folder, say):
    """Builds each test project in Checked after a Stryker run. A plain incremental build copies the module's real
    assembly back over Stryker's mutated one."""
    for csproj in tests:
        log = folder / f'rebuild-{csproj.parent.name}.build.log'
        if run_logged(['dotnet', 'build', str(csproj), '-c', config.CONFIGURATION], root, log)[0] != 0:
            say(f'WARNING: the rebuild of {csproj} after the run failed, see {log}')


def run_module(root, module, folder, lock, say=_say):
    """Runs Stryker on src/Tertius.<module> with the configuration in folder, under lock, which this process must hold.
    Returns a dict: code (Stryker's exit code), seconds, load (the 1-minute load samples), watch (Watch.text) and
    problems (why the run is not valid, each with its fix)."""
    if not lock.held():
        raise RuntimeError(f'Stryker runs only under the lock {lock.path}, held by this process')
    if not os.environ.get('TERTIUS_VULKAN_DIR'):
        sys.exit('TERTIUS_VULKAN_DIR is empty. Run the script inside the dev shell: nix develop --command python3 -I '
                 f'{sys.argv[0]} ...')
    root, folder = Path(root), Path(folder)
    tests = _test_projects(root, module, folder)
    shutil.rmtree(folder / 'out', ignore_errors=True)

    def copies():
        return [p for t in tests for p in (root / t.parent / 'bin' / config.CONFIGURATION).glob(f'*/Tertius.{module}.dll')]

    watch = Watch(folder / 'processes.log', folder / 'out' / 'logs', copies)
    # The stopOnFail file goes into the output folders, so each test project needs a build first.
    if len(_output_folders(root, tests)) < len(tests):
        _rebuild(root, tests, folder, say)
    try:
        with stop_on_fail(_output_folders(root, tests)):
            code, _, _, seconds = run_logged(stryker_command(folder), root / 'src' / f'Tertius.{module}',
                                             folder / 'run.out', started=watch.start)
    finally:
        _rebuild(root, tests, folder, say)
    problems = [f'{Path(p).relative_to(root)} lost Stryker\'s mutated assembly while the mutants ran: a build of this '
                'worktree replaced it, so the mutants after it ran the plain code and can show Survived. Build or test '
                'no Checked test project of this worktree during an official run, and run it again.'
                for p in replaced_copies(watch.copy_samples)]
    return {'code': code, 'seconds': seconds, 'load': watch.loads, 'watch': watch.text(), 'problems': problems}


def main():
    parser = argparse.ArgumentParser(description='Runs Stryker.NET on one module under the machine-wide lock.')
    parser.add_argument('module', help='the module name, for example Core for src/Tertius.Core')
    parser.add_argument('out', help='the folder with the stryker-config.json of tools/stryker/config.py')
    args = parser.parse_args()
    stop_on_signals()
    root = Path(changed_lines.repo_root())
    try:
        with Lock() as lock:
            result = run_module(root, args.module, Path(args.out).resolve(), lock)
    except (KeyboardInterrupt, Stopped):
        # The lock and the Stryker process group are already gone: the with block and run_logged ended them.
        sys.exit('stopped by a signal')
    print(f'Stryker exit code {result["code"]} after {result["seconds"]:.0f} s; {result["watch"]}')
    for p in result['problems']:
        print(f'NOT VALID: {p}', file=sys.stderr)
    sys.exit(result['code'] or (1 if result['problems'] else 0))


if __name__ == '__main__':
    main()
