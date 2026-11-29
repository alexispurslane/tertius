# The layer rule's cost against main

## Linux, the reference

One cloud GPU job on the workbench's RTX 2000 Ada (`tools/runpod/WORKBENCH.md`), job 86ada401-0e10-479f-97ca-9195767a5f04-u1, $0.0501 by the audit log. It held two trees:

- main, cfb6320d2;
- `layer`, this branch at 5b1fb40c2.

The scene is the workbench's standard timing script, `scripts/temporal-upscale-timing.json`, with `--gray-box` at 1920 × 1080 and `--gpu-run deformation..outlines`. The gray box has walls that span cells, so it shows the rule's work. The worker has no cooked shuttle, so the deck could not be timed there. `ab_run.sh` ran one warm-up run, then 5 runs per tree in alternating order, then one run per tree with step timestamps.

| | main cfb6320d2 | layer 5b1fb40c2 | Change |
|---|---|---|---|
| GPU frame span without the capture pass, median of 5 runs | 8.443 ms (spread 0.002) | 8.429 ms (spread 0.011) | −0.015 ms, every run differs |
| The light volume's pass, median | 1.333 ms | 1.318 ms | −0.015 ms |
| The sum of the pass medians without the capture pass, per run | 8.437 to 8.440 ms | 8.422 to 8.427 ms | about −0.015 ms |
| The volume's shading step, run with step timestamps | 0.0425 ms | 0.0425 ms | 0 |
| The volume's source passes and sweeps, run with step timestamps | 0.949 ms | 0.935 ms | −0.014 ms |

The rule makes the volume pass faster on Linux: a wall cell skips the taps that cross its wall's layer.

`linux-ab/` holds:

- the job's `result.json`;
- the runs' `gpu-timings.json` (`plain/`, `steps/`) and the card's clocks;
- `ab_report.py`'s output (`linux-ab-report.txt`) and the step table (`linux-ab-steps.txt`).

An earlier job, 43a08a7e-e752-4c40-ab4c-e37b4bac5ed2-u2 ($0.0294), failed before its first timed run. Its demo options left out `--gray-box`, so the demo looked for the shuttle's art, which the worker does not have (`failed-job-result.json`).

## Mac, information only

The timing deck of the fixed shuttle (model sha256 5fa69fb0be66): frame 399 of `captures/issue47/trace-before/script.json`, 120 frames at 1920 × 1080, with step timestamps. Main ran in its own git worktree of origin/main at cfb6320d2, and the branch at 5b1fb40c2. The runs alternated, and each ran under `tools/demo-timing.sh` (`mac-trace/trace.sh`, `mac-trace/trace.txt`, which quotes each run's tree line).

| Run | Tree | Frame | Volume pass | Shading step |
|---|---|---|---|---|
| 1 | main cfb6320d2 | 23.57 ms | 3.91 ms | 0.136 ms |
| 1 | branch 5b1fb40c2 | 23.57 ms | 3.94 ms | 0.136 ms |
| 2 | main cfb6320d2 | 23.47 ms | 3.87 ms | 0.136 ms |
| 2 | branch 5b1fb40c2 | 23.50 ms | 3.89 ms | 0.134 ms |
