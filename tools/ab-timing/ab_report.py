#!/usr/bin/env python3
"""Tool code (tools/README.md, "Interleaved GPU A/B timing"): summarize an interleaved local A/B timing run.

    python3 -I tools/ab-timing/ab_report.py <out-dir> [--base main] [--passes 8]

tools/ab-timing/ab_run.sh writes out/<tree>/run-<n>/gpu-timings.json, one folder per run of each tree. For each tree
the report gives the GPU frame span of each run without the `capture` pass, the headless readback that the renderer does
not do in a window (ter-fw73), and their median. For each tree except the base, it gives the change of the median
against the base, relative and in ms, whether every run of one side lies below every run of the other, and the passes
that moved most. Uses the standard library only.
"""

import argparse
import json
import statistics
import sys
from dataclasses import dataclass
from pathlib import Path

CAPTURE = "capture"
# A pass's old timer name -> its current name, so that an A/B across the rename shows the pass on one row. #152 renamed
# the screen tracer's "ray plan" to "leaving light".
RENAMED = {"ray plan": "leaving light"}


@dataclass(frozen=True)
class Run:
    span: float  # ms: the median GPU frame span of the run, without the capture pass
    passes: dict  # pass name -> its median ms


@dataclass(frozen=True)
class Change:
    base_ms: float
    variant_ms: float
    delta_ms: float
    relative: float
    separated: bool  # every run of one side lies below every run of the other
    passes: list  # (pass, base ms, variant ms), the largest change first


def read(folder: Path) -> dict:
    """tree -> its runs, in run order."""
    trees = {}
    for path in sorted((folder / "out").glob("*/run-*/gpu-timings.json"), key=lambda p: (p.parts[-3], run_number(p))):
        timings = json.loads(path.read_text())
        passes = {RENAMED.get(entry["pass"], entry["pass"]): entry["medianMs"] for entry in timings["passes"]}
        trees.setdefault(path.parts[-3], []).append(
            Run(span=timings["frame"]["medianMs"] - passes.get(CAPTURE, 0.0), passes=passes))
    return trees


def run_number(path: Path) -> int:
    return int(path.parts[-2].removeprefix("run-"))


def median_passes(runs: list) -> dict:
    names = {name for run in runs for name in run.passes if name != CAPTURE}
    return {name: statistics.median(run.passes.get(name, 0.0) for run in runs) for name in names}


def compare(trees: dict, base: str) -> dict:
    """tree -> its Change against the base tree, for every tree except the base."""
    base_runs = [run.span for run in trees[base]]
    base_ms = statistics.median(base_runs)
    base_passes = median_passes(trees[base])
    changes = {}
    for tree, runs in trees.items():
        if tree == base:
            continue
        spans = [run.span for run in runs]
        variant_ms = statistics.median(spans)
        passes = median_passes(runs)
        moved = sorted(((name, base_passes.get(name, 0.0), passes.get(name, 0.0))
                        for name in base_passes.keys() | passes.keys()), key=lambda row: -abs(row[2] - row[1]))
        changes[tree] = Change(base_ms=base_ms, variant_ms=variant_ms, delta_ms=variant_ms - base_ms,
                               relative=variant_ms / base_ms - 1,
                               separated=max(spans) < min(base_runs) or min(spans) > max(base_runs),
                               passes=moved)
    return changes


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
        print(f"  {tree}: median {statistics.median(spans):.3f}, runs {', '.join(f'{s:.3f}' for s in spans)}, "
              f"spread {max(spans) - min(spans):.3f}")
    for tree, change in compare(trees, args.base).items():
        verdict = "every run differs" if change.separated else "the runs overlap: within the noise"
        print(f"\n{tree} against {args.base}: {change.delta_ms:+.3f} ms ({change.relative:+.1%}), {verdict}.")
        for name, before, after in change.passes[:args.passes]:
            print(f"  {name}: {before:.3f} -> {after:.3f} ms ({after - before:+.3f})")
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
