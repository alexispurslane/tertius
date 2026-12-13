#!/usr/bin/env python3
"""Tool code (tools/README.md, "Interleaved GPU A/B timing"): summarize an interleaved local A/B timing run.

    python3 -I tools/ab-timing/ab_report.py <out-dir> [--base main] [--passes 8]

tools/ab-timing/ab_run.sh writes out/<tree>/run-<n>/gpu-timings.json, one folder per run of each tree. For each tree
the report gives the GPU frame span of each run without the `capture` pass, the headless readback that the renderer does
not do in a window (ter-fw73), and their median. For each tree except the base, it gives the change of the median
against the base, relative and in ms, whether every run of one side lies below every run of the other, and the passes
that moved most.

ab_run.sh also writes out/loads.csv: the 1-minute load average before and after each run, and the CPU threads. A run is
loaded when the higher of its two loads passes LOAD_BAR per thread. On aleph (#82), 8 of 10 runs of main took 11.9 to
12.8 ms at loads of 88 to 116 on 32 threads, against 8.80 to 9.19 ms for 29 of 30 runs at loads of 4 to 46: the GPU
waited for the starved CPU, and its clocks fell. The report marks each loaded run with `*` and compares the trees on
their runs under the bar. A tree with no run under the bar is compared on all its runs, with a warning. Uses the
standard library only.
"""

import argparse
import csv
import json
import statistics
import sys
from dataclasses import dataclass
from pathlib import Path

CAPTURE = "capture"
# A pass's old timer name -> its current name, so that an A/B across the rename shows the pass on one row. #152 renamed
# the screen tracer's "ray plan" to "leaving light".
RENAMED = {"ray plan": "leaving light"}
# The 1-minute load per CPU thread above which a run is loaded. #82 measured no slowdown at 1.4 per thread, and 8 of 10
# runs slow at 2.75 to 3.6.
LOAD_BAR = 2.0


@dataclass(frozen=True)
class Run:
    span: float  # ms: the median GPU frame span of the run, without the capture pass
    passes: dict  # pass name -> its median ms
    loaded: bool = False  # the 1-minute load before or after the run passed LOAD_BAR per CPU thread


@dataclass(frozen=True)
class Change:
    base_ms: float
    variant_ms: float
    delta_ms: float
    relative: float
    separated: bool  # every run of one side lies below every run of the other
    passes: list  # (pass, base ms, variant ms), the largest change first
    base_runs: int  # how many runs of the base the change compares
    variant_runs: int  # how many runs of the variant the change compares
    loaded: bool  # a side had no run under the load bar, so the change compares all runs of both sides


def read(folder: Path) -> dict:
    """tree -> its runs, in run order."""
    loaded = loaded_runs(folder / "out" / "loads.csv")
    trees = {}
    for path in sorted((folder / "out").glob("*/run-*/gpu-timings.json"), key=lambda p: (p.parts[-3], run_number(p))):
        timings = json.loads(path.read_text())
        passes = {RENAMED.get(entry["pass"], entry["pass"]): entry["medianMs"] for entry in timings["passes"]}
        tree = path.parts[-3]
        trees.setdefault(tree, []).append(Run(span=timings["frame"]["medianMs"] - passes.get(CAPTURE, 0.0),
                                              passes=passes, loaded=(tree, run_number(path)) in loaded))
    return trees


def loaded_runs(loads: Path) -> set:
    """(tree, run) of each run whose load passed the bar. A folder from before #82 has no loads.csv."""
    if not loads.is_file():
        return set()
    with loads.open(newline="") as file:
        return {(row["tree"], int(row["run"])) for row in csv.DictReader(file)
                if max(float(row["start_load"]), float(row["end_load"])) > LOAD_BAR * int(row["threads"])}


def run_number(path: Path) -> int:
    return int(path.parts[-2].removeprefix("run-"))


def median_passes(runs: list) -> dict:
    names = {name for run in runs for name in run.passes if name != CAPTURE}
    return {name: statistics.median(run.passes.get(name, 0.0) for run in runs) for name in names}


def compare(trees: dict, base: str) -> dict:
    """tree -> its Change against the base tree, for every tree except the base, on the runs under the load bar."""
    changes = {}
    for tree, all_runs in trees.items():
        if tree == base:
            continue
        loaded = not under_bar(trees[base]) or not under_bar(all_runs)
        base_side = trees[base] if loaded else under_bar(trees[base])
        runs = all_runs if loaded else under_bar(all_runs)
        base_runs = [run.span for run in base_side]
        base_ms = statistics.median(base_runs)
        base_passes = median_passes(base_side)
        spans = [run.span for run in runs]
        variant_ms = statistics.median(spans)
        passes = median_passes(runs)
        moved = sorted(((name, base_passes.get(name, 0.0), passes.get(name, 0.0))
                        for name in base_passes.keys() | passes.keys()), key=lambda row: -abs(row[2] - row[1]))
        changes[tree] = Change(base_ms=base_ms, variant_ms=variant_ms, delta_ms=variant_ms - base_ms,
                               relative=variant_ms / base_ms - 1,
                               separated=max(spans) < min(base_runs) or min(spans) > max(base_runs),
                               passes=moved, base_runs=len(base_runs), variant_runs=len(spans), loaded=loaded)
    return changes


def under_bar(runs: list) -> list:
    return [run for run in runs if not run.loaded]


def main(argv: list) -> int:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("folder", type=Path, help="the output folder passed to ab_run.sh")
    parser.add_argument("--base", default="main", help="the tree that the others are compared with")
    parser.add_argument("--passes", type=int, default=8, help="how many of the passes that moved most to print")
    args = parser.parse_args(argv)
    trees = read(args.folder)
    if args.base not in trees:
        print(f"{args.folder} has no runs of the tree {args.base}; it has {sorted(trees)}", file=sys.stderr)
        return 2
    print("GPU frame span without the capture pass, ms, per run:")
    for tree, runs in trees.items():
        spans = [run.span for run in runs]
        marked = ", ".join(f"{run.span:.3f}{'*' if run.loaded else ''}" for run in runs)
        print(f"  {tree}: median {statistics.median(spans):.3f}, runs {marked}, spread {max(spans) - min(spans):.3f}")
        if loaded := sum(run.loaded for run in runs):
            print(f"    {loaded} of {len(runs)} runs above the load bar ({LOAD_BAR} per CPU thread), marked *")
    for tree, change in compare(trees, args.base).items():
        verdict = "every run differs" if change.separated else "the runs overlap: within the noise"
        print(f"\n{tree} against {args.base}: {change.delta_ms:+.3f} ms ({change.relative:+.1%}), {verdict}.")
        if change.loaded:
            empty = [side for side in (args.base, tree) if not under_bar(trees[side])]
            print(f"  {' and '.join(empty)} {'has' if len(empty) == 1 else 'have'} no run under the load bar, so this "
                  "compares all runs, and the load can make the difference. Run again on a quieter machine.")
        elif any(run.loaded for run in trees[args.base] + trees[tree]):
            print(f"  On the {change.base_runs} runs of {args.base} and {change.variant_runs} of {tree} under the load "
                  "bar.")
        for name, before, after in change.passes[:args.passes]:
            print(f"  {name}: {before:.3f} -> {after:.3f} ms ({after - before:+.3f})")
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
