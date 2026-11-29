# The matched Linux job of #42 (prepared, not queued)

The job measures the GPU frame time of the per-surface restraint on the Linux card (RTX 2000 Ada). It runs the same benchmark as #22's job (docs/research/fine-grid-outgoing-light/runpod/job1), with a third tree. Then it runs the head tree 3 more times with step timestamps, which split the light volume's time by step.

## The trees

| Tree | Commit | What it holds |
|---|---|---|
| main | 1148e45ce | origin/main with the fix of #49 (PR #51) |
| head | c2655ade3 | the stack's head, merged with that main: #22, the rule, the asset fix, the #20 record, the per-cell write of the outgoing light, the review fixes and the step-timestamp option (off by default) |
| nocell | be476f8c0 (ref issue42-job-nocell) | the head without the per-cell write: the shading pass writes its cells' outgoing light itself, as before f9ee3d534. Made for this job only; it builds in Release |

The option adds no stamp when it is off, so the three-tree comparison measures the same work as without it.

## The command

Run it from the main checkout, which holds the spending caps:

```bash
python3 -I /Users/alexispurslane/Development/tertius/tools/runpod/gpu_job.py submit \
    --agent issue42-lead \
    --tree main=1148e45ce --tree head=c2655ade3 --tree nocell=be476f8c0 \
    --run 'DEMO_ARGS="--size 1920x1080 --video none --gray-box --gpu-run deformation..outlines" bash main/tools/runpod/ab_run.sh scripts/temporal-upscale-timing.json 5 main head nocell' \
    --run 'mkdir -p out/steps && for n in 1 2 3; do (cd head && src/Tertius.Demo/bin/Release/net11.0/Tertius.Demo --script scripts/temporal-upscale-timing.json --headless --out ../out/steps/run-$n --size 1920x1080 --video none --gray-box --gpu-run deformation..outlines --step-timestamps on) > out/steps/run-$n.log 2>&1 || true; done' \
    --output 'out/*/run-*/gpu-timings.json' --output 'out/*/run-*.log' --output 'out/clocks.csv' --timeout 800 \
    --out /Users/alexispurslane/.t3/worktrees/tertius/t3-afedcb39-4ba646a9cea031d7/docs/research/restraint-per-surface/runpod/job1
```

1. ab_run.sh builds each tree's Release demo and warms the card with main. Then it runs each tree 5 times and reverses the order of the trees every round.
2. The second command reuses the head tree's Release build and runs it 3 times with `--step-timestamps on`. Each run's gpu-timings.json then has one timing for each step of the light volume, named `directional light volume: <step>`:
   - capture (the capture raster)
   - shading (the shading raster)
   - outgoing light (the per-cell write)
   - transfer to the coarser grids
   - for bounce 1 and bounce 2: source, the sweep of the 1 m grid, of the 0.5 m grid and of the 0.25 m grid, and filter

   The timing `directional light volume` then holds only what the pass records after its last step, which is nearly nothing.

## The cost

- #22's job: 238 s counted, $0.0493, which is about $0.000207 per second. Its worst case was $0.1168.
- The third tree adds one Release build (about 55 s) and 5 runs (about 10 s each).
- The 3 runs with step timestamps add about 30 s, with no build.
- The estimate is about 380 s, or about $0.08.
- The worst case is the 800 s timeout: about $0.17.

## The number to beat

#22's job measured +0.192 ms on the GPU pass sum and on the volume pass (#22's head against the main of its day). Main now holds the #49 fix, so both sides carry it. The questions:

1. Head against main: is the cost of #22 and #42 together still about +0.19 ms, or more?
2. Head against nocell: what does the per-cell write cost or save? It adds one compute dispatch (12 to 13 in the volume) and 66,048 bytes of buffer.
3. The step runs: which steps of the volume hold its time? The step stamps cost a little on their own, so the step runs compare only with each other. The sum of the steps gives the volume's time in those runs.
