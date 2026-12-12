# Issue 282: the sun's far cascades on alternate frames

## Summary

- Each frame now draws the sun's near cascades (0 and 1) and one of its far cascades (2 and 3). It holds the other far cascade from the frame before. On the deck, the shadow pass falls from 0.79 to 0.61 ms in mean and from 0.83 to 0.62 ms at its 95th percentile, so every frame gets cheaper, not only the mean.
- The deck's GPU frame span without the capture pass falls by 0.213 and 0.204 ms (medians of two interleaved A/Bs of 5 and 7 runs).
- The deck film changes by 0.27 display levels on average, and by 0.39 in its worst frame. The boarding and the orbit ceiling's 1200-frame take do not change. The ceiling's boil stays 0.502.
- A held cascade moves with the eye, so its shadows stay in place. A far shadow lags its caster by at most one frame.

## Terms

- A held layer: a layer of the cascades' shadow map that the frame does not draw. It keeps the depth that the last submitted frame drew into it.
- The deck: `scripts/temporal-upscale-timing.json`, demo-exit's deck camera, 120 frames at 1920 × 1080 and 2/3 render scale, at −0.04 stops.
- The frame span: the GPU time from the first pass's start to the last pass's end, without the `capture` pass (the headless readback, which a window does not do), as `tools/ab-timing/ab_report.py` takes it.
- The pass sum: the per-frame sum of the passes from `deformation` to `outlines` (`--gpu-run deformation..outlines`). It also leaves out the capture pass, and the demo gives its mean and its 95th percentile per run.

## The rule

`HeldCascades` decides which layers a frame holds. The batcher calls it when it fits the sets, and the renderer commits the drawn layers once the frame is submitted.

- A frame holds the far cascade that the last submitted frame drew, and draws the other one. At most one far cascade per set is held, so the frames cost alike. #254's first version held both far cascades on every other frame, and its frames that drew both cost as before (the shadow pass's 95th percentile stayed at 0.858 ms).
- A held cascade keeps the matrix, the box and the texels of its draw. The matrices take positions relative to the eye, so the held matrix moves by the eye's step since the draw. #254's scratch patch kept the matrix as it was, and so moved every shadow of the held layer by the eye's step.
- A frame draws a far cascade instead of holding it when a hold would not cover what a draw covers. That happens when the last submitted frame did not draw the cascade, when another light holds the set, or when the eye stepped into another reference frame. It also happens when this frame's fit has other texels (the lens changed). Last, it happens when this frame's slice of the view leaves the held box with less clearance than the shadow filter and the normal offset need. The fit leaves 4 texels around the slice's sphere and the filter needs 3. So a hold survives about a texel of motion of the slice: about 0.1° of turn per frame for cascade 2 and 0.06° for cascade 3. A turning view draws every cascade and saves nothing. On the deck the shadow pass falls by about one far cascade's cost, so its frames hold.

## The cost

Interleaved A/Bs on aleph (RX 9060 XT, RADV), the ReadyToRun publish, `tools/ab-timing/ab_run.sh` with the exclusive GPU lock. Main is 512e4158a.

| A/B | Frame span, main | Frame span, held | Change |
|---|---:|---:|---:|
| 5 runs ([results/ab-5runs.txt](results/ab-5runs.txt)) | 8.737 ms | 8.524 ms | −0.213 ms, every run |
| 7 runs ([results/ab-7runs.txt](results/ab-7runs.txt)) | 8.734 ms | 8.531 ms | −0.204 ms |

The shadow pass over the runs of both A/Bs ([results/shadow-pass.txt](results/shadow-pass.txt)):

| Shadow pass | Main | Held |
|---|---:|---:|
| Mean, median over runs | 0.792 / 0.796 ms | 0.607 / 0.610 ms |
| 95th percentile, median over runs | 0.829 / 0.837 ms | 0.618 / 0.621 ms |

Other sessions loaded the machine to between 15 and 34 during the A/Bs. In some runs of both trees, a few frames took 3 ms more, and those runs' pass-sum p95 rose to about 11.8 ms ([results/frame-mean-p95.txt](results/frame-mean-p95.txt)). In the runs without such frames, the pass sum's mean falls from about 8.68 to about 8.52 ms, and its p95 from about 8.88 to about 8.70 ms. That selection is made after the fact, so the pass's own p95 above is the clean evidence that the frames that draw got cheaper. The share tables are in [results/deck-main-512e4158a.md](results/deck-main-512e4158a.md) and [results/deck-held.md](results/deck-held.md).

## The picture

[videos/deck-main-left-held-right.mp4](videos/deck-main-left-held-right.mp4): the deck film, main on the left and the held cascades on the right, at game speed.

| Film | Mean change | Worst frame | Pixels over 8 levels |
|---|---:|---:|---:|
| Deck, 120 frames, −0.04 stops | 0.265 levels | 0.394 levels | 0.05% |
| Boarding (`docs/research/issue-237/boarding.json`), 180 frames, −5.043 stops | 0.000 | 0.001 | 0 |
| Orbit ceiling's long take (`rect-lamps-long.json`), 1200 frames, −2.389 stops | 0.000 | 0.000 | 0 |

The deck's changes are soft patches on the near floor, in the probes' indirect light, whose noisy history follows a different path when one far shadow is a frame old. No shadow edge moves. The orbit ceiling's 7-window boil is 0.502 ± 0.016 in both trees ([results/boil-main.txt](results/boil-main.txt), [results/boil-held.txt](results/boil-held.txt)).

## Tests

| Test | What it holds |
|---|---|
| `HeldCascadeTests.TheFarCascadesAreHeldOnAlternateFramesOneAtATime` | Every frame after the first holds exactly one far cascade, the other one each frame |
| `HeldCascadeTests.AHeldCascadeMapsPointsFixedInTheFrameWhereTheFrameThatDrewItDid` | A held matrix moves with the walking eye: fixed points keep their texel and depth |
| `HeldCascadeTests.AFarCascadeIsDrawnAgainWhenTheViewTurnsOutOfItsHeldBox` | A turn of 1° per frame holds nothing |
| `HeldCascadeTests.EveryHeldCascadeHoldsTheViewsSliceWithTheClearanceOfTheShadowFilter` | Over 300 random steps and turns, every held box covers the slice with the filter's clearance |
| `HeldCascadeTests.NothingIsHeldOnTheFrameAfterAChangeOfReferenceFrameLightOrLens` | A new reference frame, a new light, a new lens or a frame that drew no map breaks the hold |
| `HeldCascadeTests.AHeldCascadeKeepsTheLightDirectionOfItsDraw` | Under a turning sun, a held matrix stays the one of its draw |
| `ShadowTests.AStillViewDrawsThreeOfTheSunsFourCascadesInEveryFrameAfterTheFirst` | The frame draws 4, then 3 cascades |
| `ShadowTests.TheFrameAfterOneWithoutAShadowMapDrawsAllFourCascades` | A frame without casters breaks the hold |
| `ShadowTests.AFarMovingCastersShadowLagsItByAtMostOneFrame` | At 180 m and 600 m, a moving box's shadow is where this frame or the one before puts it, never older |

Tests that render two scenes one after the other on one renderer now render each scene twice (`RenderSettled`), because the first draw holds one far cascade of the scene before. The six Host tests that fail on this branch fail on main 512e4158a too.

## Reproduction

- The A/B: `DEMO_ARGS='--size 1920x1080 --video none --step-timestamps on --exposure -0.04 --gpu-run deformation..outlines' bash tools/ab-timing/ab_run.sh <out> scripts/temporal-upscale-timing.json 7 main=<main tree> held=<this tree>`, then `tools/ab-timing/ab_report.py`, [scripts/runs.py](scripts/runs.py) and [scripts/sm.py](scripts/sm.py).
- The films: the published demo of each tree with `--headless --out <dir> --video <file>.mkv --fps 60` and the exposure above, then [scripts/mkvdiff.py](scripts/mkvdiff.py) on the two videos.
