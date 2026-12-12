# The reflection grain on the terminal floor (#255)

Issue #255 says that after #247 (pull request #252) the reflection on the shadowed terminal floor of the shuttle walk shows more grain than before. The floor lies beside the bright terminal door. This record measures the cause in the order of the issue's Diagnosis, compares two cures with the path trace of #247, and gives the cost of the chosen cure.

No Unreal Engine source code was read or used for this work.

## The result

- The grain comes from two causes together. A reflection ray on that floor either misses (0 light) or meets a lit surface (about 50 scene units), so one ray's light jumps between the two. And #252 shortened the floor's history from 16.0 to 13.7 frames on average.
- The rays that the screen shows are less noisy than the rays that the ray scene lights, but the lit rays carry only 14% of the light. They are not the main cause.
- The cure gives each pixel the mean of every reflection ray that fits it: its own ray, if it has one, and the rays of its four nearest 2 × 2 blocks whose chosen pixel fits it. The floor's grain falls from 0.25 of the mean light on main to 0.11, which is below the 0.20 of the tree before #247.
- The floor's level stays inside the path trace's band in every measured frame. Within 12 m of the eye it is 0.96 to 1.00 of the trace, and 1.15 at frame 100.
- The resolve costs 0.015 ms more. The frame span on the deck and in the exit cabin does not change beyond the noise.

[videos/boarding-floor-crop-main-left-fix-right.mp4](videos/boarding-floor-crop-main-left-fix-right.mp4) shows the floor crop at game speed, main on the left and the fix on the right. [videos/boarding-main-left-fix-right.mp4](videos/boarding-main-left-fix-right.mp4) shows the full frame at half size.

![The floor crop at film frame 75: main on the left, the fix on the right](pictures/floor-crop-frame75-main-left-fix-right.jpg)

## The takes

All takes film [boarding.json](../issue-237/boarding.json): 180 frames of the boarding at 1920 × 1080 (render size 1280 × 720), at a fixed exposure of −5.043 stops. The research trees carry #242's dump patch ([dump.patch](scripts/dump.patch)), and [mpatch.py](scripts/mpatch.py) adds two images to it: the precise reflection history's length and the resolve's sample. [dumpv.sh](scripts/dumpv.sh) dumps film frames 70 to 81 three times: the full picture, `TERTIUS_PROBE_VIEW=1` (the probes' diffuse light) and `TERTIUS_PROBE_VIEW=2` (the direct light). The reflection is the full image less the two views.

The measured region is the shadowed terminal floor within 12 m of the eye: pixels whose normal is within 18° of up and whose direct diffuse light is under 2% of the lit ground's ([common.py](scripts/common.py)).

The trees:

| Name | Tree |
|---|---|
| before #247 | 1532719f2, the main branch before #252 merged |
| main | 77f7337a3, the main branch with #252 |
| R1, R2 | main with a prototype resolve (below) |
| fix | this branch |

## The grain metric

The grain of an image region is the mean of |value − its 5 × 5 box mean| over the region's pixels. The relative grain is that number divided by the region's mean value ([grain.py](scripts/grain.py)). The step is the mean |value − the same pixel's value one frame before|.

## Diagnosis 1: the ray light's variance against the history's length

[results/an1.txt](results/an1.txt) and [results/plan.txt](results/plan.txt), floor within 12 m, frames 70 to 81:

| Tree | History, mean frames | History at most 8 frames | Pixels with their own ray | The resolve's sample, relative grain | The picture's reflection, relative grain |
|---|---|---|---|---|---|
| before #247 | 16.0 | 24% | 17% | 1.127 | 0.197 |
| main | 13.7 | 29% | 22% | 1.277 | 0.251 |

An average of N independent samples has a relative grain of about (sample's relative grain) / √N. That estimate gives 1.127 / √16.0 = 0.282 before #247 and 1.277 / √13.7 = 0.345 on main, a rise of 22%. The measured rise is 27% (0.197 to 0.251). So the noisier sample and the shorter history together explain most of the rise. Neither explains it alone: the sample's grain rose 13%, and the history's √N fell 8%.

## Diagnosis 2: shown hits against lit hits

A classification run ([classify-lit.py](scripts/classify-lit.py), [classify-marks.py](scripts/classify-marks.py), [classify-kind.py](scripts/classify-kind.py)) writes each ray's kind into the 14 bits of its record's age field. This changes the history, so the run is used for the kinds and the light only. [results/an3.txt](results/an3.txt), main's block rays on the floor:

| Kind | Share of rays | Mean light | Coefficient of variation | Share of the light |
|---|---|---|---|---|
| Unguided miss | 0.561 | 0 | – | 0 |
| Guided ray that does not count | 0.009 | 0 | – | 0 |
| Lit hit (the ray scene lights it) | 0.075 | 41.2 | 1.52 | 0.138 |
| Shown hit (the screen shows it), unguided | 0.354 | 53.6 | 1.05 | 0.853 |
| Shown hit, guided | 0.001 | 133.8 | 0.31 | 0.009 |

The lit hits are noisier than the shown hits (coefficient of variation 1.52 against 1.05), but they are 7.5% of the rays and carry 14% of the light. The rays that pixels trace for themselves show the same shares.

The larger term is the misses. Before #247, a ray that left the screen read the environment map, which gave 63% of the rays a mean light of 2.96 ([results/raw2.txt](results/raw2.txt)). Under #247, such a ray meets the ray scene or the black sky, so 56% of the rays bring 0. #247 removed the map's light on purpose, because the map holds the light at the eye. With it, the single ray's relative grain rose from 1.15 to 1.32 ([results/rawgrain.txt](results/rawgrain.txt)).

So the fault is in the sample, not in the lighting of the hits: one ray per pixel cannot resolve a lobe that meets the dark sky and a lit wall in about equal parts.

## Diagnosis 3: the cheapest cure

A pixel's reflection needs more rays, not better ones. The renderer already traces one ray for each 2 × 2 block and gives some pixels a ray of their own. Each pixel used one of them. The cures reuse the rays of the neighbor blocks in the resolve, without new rays. Stachowiak's stochastic screen-space reflections (SIGGRAPH 2015) reuse neighbor rays too, but they divide by the sum of the rays' weights, a ratio estimator. The cures here take the plain mean, and each reused ray is weighed by the receiving pixel's own density along its direction. That mean keeps the pixel's expected light where the neighbor drew its ray from the same distribution as the pixel's own lobe. Where the two lobes differ, the weight is off by the quotient of their densities. The rule `fits` limits that difference, as it already did when a pixel took its block's ray before #255, and the weight's cap `MostRayWeight` also holds it.

| Variant | Which rays a pixel takes | Mean light | Relative grain | History | Frame 80, floor / trace | Frame 80, under the hull / trace |
|---|---|---|---|---|---|---|
| main | its block's ray or its own | 2.011 | 0.250 | 13.7 | 0.85 | 0.76 |
| R1 ([r1-prototype.py](scripts/r1-prototype.py)) | the rays of its 4 nearest blocks that lie in its plane | 2.294 | 0.146 | 12.8 | 1.00 | 0.93 |
| R2 ([r2-prototype.diff](scripts/r2-prototype.diff)) | its own ray and the rays of its 4 nearest blocks that fit it | 2.370 | 0.106 | 12.4 | 1.04 | 0.99 |

A ray fits a pixel by the plan's rule `fits`: the planes agree, the normals agree within 25°, and under the precise history the mirror directions lie inside the lobe. R2 uses one rule for the plan and the resolve, and it has less grain. So the fix takes R2's rule, with two corrections to the prototype. R2 skipped the block rays that did not trace, and the fix counts them as rays of 0 light, as the pixel's own ray counts. And R2 weighed a block's ray at the density that the block's tracer recorded where the pixel had its own ray, which is the fault of ticket ter-xo83. The fix always weighs a block's ray at the pixel's own density. At frame 80, R2 reads 1.04 of the trace on the floor and the fix 1.00.

## The fix

`screen_trace_resolve.comp` gathers the rays that fit the pixel (`fittingRaysOf`). A ray that brings no light counts as a ray of 0 light, as it did when a pixel took one ray. The sample age takes the youngest age code of the rays that bring light, and the moved mark is set if any of them has it. The hit distance stays that of the pixel's own ray or block ray. `fits` moved from the leaving light pass to `screen_trace.glsl`, so the plan and the resolve share it.

The test `AGlossyFloorsSampleTakesTheRaysThatFitItAndVariesAtMostHalfAsMuchAsOneRay` renders a glossy floor under a lit panel. It requires the resolve's sample to have at most half the relative variance of one block ray. Before the fix the ratio was 0.78, and the test failed.

## The level against the trace

[results/cellsF.txt](results/cellsF.txt) compares the reflection with #247's path trace on cells of 8 × 8 render pixels ([cells.py](scripts/cells.py), [dumpacc.sh](scripts/dumpacc.sh)). The band is the 10th to the 90th percentile of the trace's cells.

| Frame | Floor, trace | band | main / trace | fix / trace | Under the hull, trace | band | main / trace | fix / trace |
|---|---|---|---|---|---|---|---|---|
| 40 | 2.526 | 0.642 to 4.627 | 0.86 | 0.96 | 0.208 | 0 to 0.506 | 0.73 | 0.94 |
| 55 | 2.198 | 0.614 to 4.190 | 0.89 | 1.00 | 0.171 | 0 to 0.388 | 0.91 | 1.13 |
| 59 | 2.115 | 0.600 to 4.081 | 0.90 | 1.00 | 0.172 | 0 to 0.401 | 0.89 | 1.09 |
| 61 | 2.081 | 0.590 to 4.037 | 0.90 | 1.00 | 0.172 | 0 to 0.388 | 0.89 | 1.08 |
| 65 | 2.045 | 0.571 to 3.989 | 0.90 | 1.00 | 0.171 | 0 to 0.388 | 0.84 | 1.03 |
| 80 | 2.225 | 0.545 to 4.180 | 0.85 | 1.00 | 0.167 | 0 to 0.392 | 0.76 | 0.96 |
| 100 | 1.673 | 0.151 to 3.566 | 1.03 | 1.15 | 0.183 | 0 to 0.453 | 0.63 | 0.81 |

Every value of the fix lies inside the band. The fix raises the floor's level by 11.5% (frame 61) to 16.9% (frame 80). The resolve's sample keeps its expected light: its mean on the floor is 26.10 with the fix against 26.11 on main ([an4.py](scripts/an4.py), [results/an4.txt](results/an4.txt)). The precise history's mean holds 0.815 of the sample's mean on main and 0.941 with the fix. So the higher level comes from the history: it loses less of a less noisy sample's light, most likely in its clamp to the fast history's range.

[results/grainF.txt](results/grainF.txt), frames 70 to 81:

| Tree | Region | Mean light | Step (relative) | Grain (relative) | History |
|---|---|---|---|---|---|
| before #247 | floor, within 12 m | 1.512 | 0.433 (0.286) | 0.298 (0.197) | 16.0 |
| main | floor, within 12 m | 2.011 | 0.731 (0.363) | 0.504 (0.250) | 13.7 |
| fix | floor, within 12 m | 2.286 | 0.443 (0.194) | 0.243 (0.106) | 12.3 |
| main | ground beyond 12 m | 0.171 | 0.038 (0.220) | 0.059 (0.347) | – |
| fix | ground beyond 12 m | 0.203 | 0.034 (0.165) | 0.047 (0.233) | – |

The fix also lowers the frame-to-frame step on the floor, from 0.363 to 0.194 of the mean.

## The cost

`tools/ab-timing/ab_run.sh` timed main and the fix in 4 alternating runs each on aleph (RX 9060 XT, RADV), at 1920 × 1080 with a render size of 1280 × 720 (2/3 scale), on the deck walk and in the exit cabin ([results/ab-deck.txt](results/ab-deck.txt), [results/ab-cabin.txt](results/ab-cabin.txt)).

| Scene | main, frame span | fix, frame span | Change | screen trace resolve |
|---|---|---|---|---|
| Deck | 8.884 ms | 8.851 ms | −0.033 ms, inside the noise | 0.040 → 0.054 ms |
| Exit cabin | 8.708 ms | 8.707 ms | −0.002 ms, inside the noise | 0.043 → 0.057 ms |

The share table, median over runs, in ms ([shares.py](scripts/shares.py), [results/shares.txt](results/shares.txt)):

| Scene | Tree | Span | Probes | Reflections | Shadows | Direct light | FSR | The rest |
|---|---|---:|---:|---:|---:|---:|---:|---:|
| Deck | main | 8.88 | 3.02 | 0.86 | 1.80 | 0.53 | 0.54 | 2.12 |
| Deck | fix | 8.85 | 3.02 | 0.88 | 1.80 | 0.53 | 0.54 | 2.09 |
| Exit cabin | main | 8.71 | 3.16 | 0.87 | 0.85 | 0.70 | 0.58 | 2.55 |
| Exit cabin | fix | 8.71 | 3.16 | 0.88 | 0.85 | 0.70 | 0.58 | 2.54 |

The reflections' share grows by 0.015 ms in both scenes, the resolve's gather of up to five rays. No other part changes beyond the noise. The deck stays over the 8.6 ms budget, as it was on main. The deck's budget is #254's work.


## Scripts

The scripts read the dumps from a scratch directory that holds `h247` (#247's dumps and trace) and `h255` (this issue's dumps). They take that directory as their first argument. `SCRATCH` and `REPO` in the shell scripts are the scratch directory and a Tertius checkout with the art.

| Script | Purpose |
|---|---|
| [dump.patch](scripts/dump.patch), [mpatch.py](scripts/mpatch.py) | the research dumps, with the history's length and the resolve's sample |
| [dumpv.sh](scripts/dumpv.sh) | dumps frames 70 to 81 with the two views |
| [dumpacc.sh](scripts/dumpacc.sh) | dumps the trace's frames for the level table |
| [an1.py](scripts/an1.py), [plan.py](scripts/plan.py), [an4.py](scripts/an4.py) | Diagnosis 1: the history and the sample's grain, and the sample's and the history's means with the fix |
| [classify-*.py](scripts/), [an3.py](scripts/an3.py), [raw2.py](scripts/raw2.py), [rawgrain.py](scripts/rawgrain.py) | Diagnosis 2: the kinds of rays and their light |
| [r1-prototype.py](scripts/r1-prototype.py), [r2-prototype.diff](scripts/r2-prototype.diff) | the two cures |
| [grain.py](scripts/grain.py), [cells.py](scripts/cells.py) | the grain and the level against the trace |

## Prevention

The reflection's research now reports the grain of a shadowed floor beside a bright opening with every change, next to its level against the trace. The unit test above keeps the sample's variance at most half that of one ray.
