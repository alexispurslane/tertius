# The matched Linux job of #42

Job 7f6e974d-3084-48b5-bf38-2a1a4b543df2-u2 on the RTX 2000 Ada under NVIDIA's Linux driver, 2026-11-28: 352 s of
execution, counted as $0.0676. One attempt, submitted by the line orchestrator with the user's approval. `request.md`
is the request with its command, `result.json` the job's result, and `out/` its files. `python3 -I
tools/runpod/ab_report.py docs/research/restraint-per-surface/runpod/job1 --base main` reproduces the comparisons.

The benchmark is #22's: `scripts/temporal-upscale-timing.json` at 1920 × 1080 with the gray box, 120 frames per run,
5 runs per tree in alternating order, after one warm-up run of main.

| Tree | Commit | What it holds |
|---|---|---|
| main | 1148e45ce | main with the fix of #49 (PR #51) |
| head | c2655ade3 | the stack of #22 and #42, merged with that main |
| nocell | be476f8c0 | the head with the outgoing pass removed: the shading pass writes its cells' outgoing light itself |

## Results

The medians of 5 runs, in ms.

| Tree | GPU pass sum, deformation to outlines | Volume pass |
|---|---:|---:|
| main | 8.272 | 1.159 |
| head | 8.445 | 1.332 |
| nocell | 8.465 | 1.350 |

- Head against main: +0.173 ms, all of it in the volume pass (1.159 to 1.332 ms). Every run is apart. #22's job
  measured +0.192 ms for #22 alone.
- The head's first run has a pass sum of 9.193 ms. Its extra time lies in passes outside the volume, and its volume
  pass (1.329 ms) is like the other runs'.
- The per-cell write (head against nocell) saves 0.018 ms of the volume pass. Every run is apart: the head's volume pass
  takes 1.329 to 1.336 ms, and nocell's 1.349 to 1.350 ms. In the frame's pass sum the runs overlap, because of the
  head's first run.
- Caution: main's volume pass took 0.992 ms in #22's job and takes 1.159 ms here. Main gained the fix of #49 between the
  two jobs, and this job's worker is 2% to 3% slower in the passes that neither change touches. Do not compare numbers
  across the two jobs without that.

## The volume by step

The head with `--step-timestamps on`, the median of 3 runs, in ms. The step stamps cost a little on their own, so
these runs compare only with each other.

| Step | Bounce 1 | Bounce 2 |
|---|---:|---:|
| Capture (the raster) | 0.197 | |
| Shading of the lighting groups | 0.042 | |
| Outgoing light (`volume_outgoing.comp`) | 0.007 | |
| Transfer to the coarser grids | 0.012 | |
| Source | 0.195 | 0.198 |
| Sweep of the 1 m grid | 0.084 | 0.084 |
| Sweep of the 0.5 m grid | 0.097 | 0.097 |
| Sweep of the 0.25 m grid | 0.098 | 0.098 |
| Filter | 0.056 | 0.079 |

The steps sum to 1.342 ms. The capture and the two source passes hold 0.590 ms, 44% of it. The six sweeps hold
0.558 ms.
