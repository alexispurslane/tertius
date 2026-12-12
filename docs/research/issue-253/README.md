# Rough reflections from their own place (#253)

Issue #253 says that rough reflections must take their light from their own place, and not from the environment map, which holds the light at the eye. This record compares the two designs that the issue names, gives the measurements that chose the hand-over roughness between the reflection rays and the probes, and names the faults that remain.

## Summary

- Design P, the screen probes' own light around the lobe, won over design R, reflection rays at every roughness. Both bring the rough floor's level near the path trace. R cost 2.1 to 2.2 ms more than main, and P's prototype 0.58 ms.
- The production P reads the probes' filtered cells around the lobe's dominant direction, each by its angle to that direction, and mixes toward the probes' irradiance as the lobe widens. The read has no random part.
- The hand-over moved from 0.40 to 0.50 down to 0.15 to 0.25. At the demo's usual roughness of 0.38 and at 0.25, P cut the boarding floor's grain from 0.08 to 0.11 of the mean light to 0.006, and the slow mottle to a third.
- On main with #249's guiding merged, the branch costs +0.06 ms on the deck, within the noise, and −0.04 ms in the exit cabin. The probes' integration costs 0.18 ms more, and the reflection rays 0.10 to 0.21 ms less.
- P keeps two faults. It reads 2 to 30 times the trace's light on the far ground in the hull's shadow, which is near black (0.04 to 0.2) and shows as a light haze. And it shares the probes' trail behind the walker's boots (#260).

## Terms

- The reflection of a pixel is its picture minus the probes' diffuse light (`TERTIUS_PROBE_VIEW=1`) and minus the direct light (`TERTIUS_PROBE_VIEW=2`), in luminance. The light of a glowing surface stays in it.
- The floor is the shadowed ground within 12 m of the eye, and the far ground is the shadowed ground beyond 12 m, which lies under the shuttle's hull. A pixel is in shadow when its direct diffuse light is under 2 % of the ground's 95th percentile.
- The level is the mean reflection of a region over the mean of the path trace of #247's `pt` in its GGX mode, at the same pixels (cells of 8 × 8 render pixels, 4 points per cell).
- The grain is the mean of |reflection − its 5 × 5 box mean| (#257's measure). The step is the mean |reflection(t + 1) − reflection(t)|. The mottle is the mean |B(t + 4) − B(t)| of B, the 15 × 15 box mean of the reflection: the slow, wide part of the change. Each is also given as a share of the region's mean.

## The two designs

Design R traces reflection rays at every roughness, fewer per pixel as the lobe widens (research tree with `MaxRoughness` 1.0). Design P reads the probes' light around the lobe and lets the probes' temporal filter hold it.

Level against the trace on the boarding walk, frames 40 to 100 ([results/lvl04.txt](results/lvl04.txt), [results/lvl08.txt](results/lvl08.txt)):

| Roughness, region | main / trace | R / trace | P / trace |
|---|---|---|---|
| 0.4, both regions | 0.89 to 1.21 | not dumped | 0.86 to 1.23 |
| 0.6, under the hull | 2.30 to 5.31 | 0.57 to 0.82 | 1.41 to 1.66 |
| 0.6, terminal floor | 0.11 to 0.23 | 0.64 to 0.84 | 0.61 to 0.72 |
| 0.8, under the hull | 0.84 to 1.99 | 0.60 to 0.85 | 1.29 to 1.40 |
| 0.8, terminal floor | 0.09 to 0.20 | 0.52 to 0.73 | 0.67 to 0.74 |

Cost on aleph (RX 9060 XT, RADV) at 1920 × 1080 with a render size of 1280 × 720, 4 alternating runs each:

| Scene | R against main | P prototype against main |
|---|---|---|
| Deck | +2.08 ms (reflection rays 0.30 → 1.71 ms) | +0.58 ms (probes' integration +0.20, temporal +0.21) |
| Exit cabin | +2.24 ms (reflection rays 0.25 → 1.92 ms) | +0.58 ms |

R brought the level nearer the trace, but it grained on rough walls and fell low at 0.8 on the terminal floor. Its per-pixel passes cost about 0.5 ms however few rays it traced. So P was chosen.

## The production P

The prototype drew 8 GGX directions per pixel and frame from the cells. A first production draft drew 4, and a single frame of a rough sphere then varied by up to 16 % between neighbouring pixels (`ARoughSurfaceShowsNoSingleStars` with the probes on). The production read has no random part:

- A lobe about as wide as one cell (α = 0.2, roughness 0.45) reads the 3 × 3 filtered cells around its dominant direction. Each cell weighs a Gaussian of its angle to that direction, of width 0.2 rad ("The cell read on curved mirrors").
- The widest lobe (α = 1) reads the probes' irradiance over π around that direction. With the normal, the eye and the reflection aligned, GGX's D is 1/π at α = 1, so the lobe weights the directions by their cosine alone.
- Lobes between them mix the two by α.

ARCHITECTURE.md, "Screen probes", gives the code.

### The cell read on curved mirrors

The first production read was bilinear on the probes' octahedral map. The cells are about 0.44 rad (25°) apart, and the map's axes are not the sphere's. So a curved mirror showed the cells' shapes: the balls of the `roughness-row` scene showed dark stars at roughness 0.3 to 0.6, which main's map did not show.

The read now weighs the 3 × 3 cells around the direction's cell by a Gaussian of the angle between the direction and each cell's middle, of width 0.2 rad. Widths of 0.2, 0.25 and 0.32 rad all removed the stars, and the wider ones blurred more. A width of 0.15 rad left blocky shapes. A width of 0.25 rad also let a floor of roughness 0.25 reflect a glow at its horizon: `AFloorUnderARoofReflectsNoneOfTheGlowingGroundThatLiesBelowItsHorizon` read 0.115 against its bar of 0.1, and reads 0.056 at 0.2 rad.

![The roughness row's balls at roughness 0.3 to 0.6. Rows: main, the bilinear read, the Gaussian of 0.2 rad, the Gaussian of 0.32 rad](pictures/row-balls-rows-main-bilinear-kernel020-kernel032.jpg)

`ARoughBallLevelWithTheEyeReflectsTheHorizonAsAStraightLine` holds it. A ball of roughness 0.4, level with the eye, reflects a glowing ceiling over a black floor. The dark edge under the ball's middle, at 15 % of the light above it, ran 1.9 pixels out of level with the bilinear read, with a notch at the middle. It runs 0.4 pixels out of level at 0.25 rad and 0.1 pixels at 0.2 rad.

## The hand-over

`DemoScenes.UsualRoughness` is 0.38, so nearly every demo surface sat just under the old hand-over at 0.40 and traced a quarter ray per pixel over a lobe about 22° wide. The orchestrator asked for the hand-over to be measured at 0.38 and 0.25, for grain, mottle and the boots' trail, and set where P looks better.

The research trees ([scripts/research-dump.patch](scripts/research-dump.patch)) set every material of roughness 0.38 to `TERTIUS_RESEARCH_ROUGHNESS` and the tracer's `MaxRoughness` to `TERTIUS_MAX_TRACE_ROUGHNESS`. Main kept its hand-over of 0.5. P took a `MaxRoughness` equal to the surfaces' roughness, so they took the probes' reflection alone ([scripts/dumpH.sh](scripts/dumpH.sh), [scripts/measH.py](scripts/measH.py), [scripts/lvlH.py](scripts/lvlH.py)).

The floor, frames 70 to 81 ([results/handover-70-81.txt](results/handover-70-81.txt)):

| Roughness | Tree | Mean | Grain | Step | Mottle |
|---|---|---:|---:|---:|---:|
| 0.38 | main, rays | 2.286 | 0.106 | 0.194 | 0.111 |
| 0.38 | P | 2.647 | 0.006 | 0.015 | 0.039 |
| 0.25 | main, rays | 3.004 | 0.080 | 0.145 | 0.102 |
| 0.25 | P | 3.398 | 0.006 | 0.015 | 0.038 |

Frames 120 to 131, as the walker turns ([results/handover-120-131.txt](results/handover-120-131.txt)), give the same order: the mottle is 0.270 against 0.178 at 0.38, and 0.357 against 0.186 at 0.25.

Level against the trace ([results/handover-level.txt](results/handover-level.txt)):

| Roughness | Region | Frame | main | P |
|---|---|---|---:|---:|
| 0.38 | floor | 75, 125 | 1.02, 1.13 | 1.15, 1.02 |
| 0.38 | far ground | 75, 125 | 1.00, 1.52 | 2.29, 6.23 |
| 0.25 | floor | 75, 125 | 1.03, 1.18 | 1.15, 0.80 |
| 0.25 | far ground | 75, 125 | 0.96, 2.28 | 9.47, 31.72 |

![The floor crop at frames 40, 80, 120 and 160, roughness 0.38: main on the left, P on the right](pictures/floor-crop-38-main-left-P-right.jpg)

[videos/floor-crop-38-main-left-P-right.mp4](videos/floor-crop-38-main-left-P-right.mp4) and [videos/floor-crop-25-main-left-P-right.mp4](videos/floor-crop-25-main-left-P-right.mp4) show the floor crop at game speed, main on the left and P on the right.

P looks better at both roughnesses. It is still and clean where the rays grain and sparkle. It loses the sharp sheen toward the bright door and the sharp reflection of the pillar under the hull, and it keeps a soft glow of both. So the hand-over moved to `MaxRoughness` 0.25: the rays alone below 0.15, the blend from 0.15 to 0.25, and the probes' reflection from 0.25 up. Below 0.15, a GGX lobe is less than half as wide as a probe's cell, about 14°, so the probes' reflection would take a glossy floor's gloss away. #258's denoise keeps that band.

## The acceptance measurements

These were taken on the branch's final shader with main at 5406484f0 merged, which holds #249's guiding of the probes' rays. Main's columns are main at 5406484f0. The trace is #247's path trace of the same frames.

### Criterion 1: the level under the hull

The ground under the hull is the shadowed ground beyond 12 m. The table gives the mean reflection over the trace's, and in parentheses the mean against the trace's band from p10 to p90 of its cells. The hand-off is at about frame 60 ([results/merged-level-04.txt](results/merged-level-04.txt), [results/merged-level-06.txt](results/merged-level-06.txt), [results/merged-level-08.txt](results/merged-level-08.txt)).

| Roughness | Frame | Trace mean (p10 to p90) | main | #253 |
|---|---|---|---:|---:|
| 0.4 | 40, 55 | 0.217 (0.000 to 0.553), 0.180 (0.002 to 0.408) | 0.216, 0.199 | 0.431, 0.423 |
| 0.4 | 65, 80, 100 | 0.175 (to 0.408), 0.172 (to 0.400), 0.189 (to 0.437) | 0.187, 0.179, 0.184 | 0.430, 0.399, 0.333 |
| 0.6 | 40, 55 | 0.226 (0.016 to 0.569), 0.194 (0.016 to 0.480) | 0.520, 0.734 | 0.373, 0.343 |
| 0.6 | 65, 80, 100 | 0.182 (to 0.402), 0.171 (to 0.411), 0.186 (to 0.473) | 0.961, 0.877, 0.500 | 0.339, 0.302, 0.282 |
| 0.8 | 40, 55 | 0.168 (0.024 to 0.374), 0.150 (0.023 to 0.333) | 0.141, 0.203 | 0.369, 0.335 |
| 0.8 | 65, 80, 100 | 0.143 (to 0.309), 0.135 (to 0.289), 0.138 (to 0.309) | 0.267, 0.265, 0.168 | 0.326, 0.298, 0.285 |

At 0.6 the branch lies inside the band in every frame, and main lies above it in every frame. At 0.4 and 0.8 the branch lies near the band's top: inside it in frames 40 and 100, and at 0.4 in frame 80 too, and up to 6 % over p90 in the other frames from 55 to 80. Main lies inside the band at 0.4 and 0.8. The excess is the haze of "The faults that remain".

![Boarding frames 40 (top) and 100 (bottom): main on the left, #253 on the right](pictures/boarding-frames-40-100-main-left-253-right.jpg)

[videos/boarding-main-left-253-right.mp4](videos/boarding-main-left-253-right.mp4) shows the whole boarding at game speed, main on the left and #253 on the right.

### Criterion 2: boil and mottle

The floor and the far ground at the demo's roughness of 0.38, by the measures of "Terms", each as a share of the region's mean ([results/merged-boil-38.txt](results/merged-boil-38.txt)):

| Frames | Region | Tree | Step | Grain | Mottle |
|---|---|---|---:|---:|---:|
| 70 to 81 | floor | main | 0.194 | 0.106 | 0.111 |
| 70 to 81 | floor | #253 | 0.021 | 0.007 | 0.051 |
| 70 to 81 | far ground | main | 0.160 | 0.231 | 0.235 |
| 70 to 81 | far ground | #253 | 0.066 | 0.043 | 0.176 |
| 120 to 131 | floor | main | 0.247 | 0.097 | 0.271 |
| 120 to 131 | floor | #253 | 0.049 | 0.004 | 0.183 |
| 120 to 131 | far ground | main | 0.631 | 0.326 | 0.935 |
| 120 to 131 | far ground | #253 | 0.154 | 0.046 | 0.388 |

The branch changes less from frame to frame than main in every region and window.

### Criterion 3: the roughness ramp

The `roughness-row` scene's strips run from roughness 0 to 1 in steps of 0.1. Main grains on the strips from 0.2 to 0.4 and steps from a brown reflection to gray at 0.5, its old hand-over. The branch's ramp has no step at its hand-over from 0.15 to 0.25.

![The roughness row's strips, roughness 0 to 1 from left to right: main (top) and #253 (bottom)](pictures/row-strips-rows-main-253.jpg)

### Criterion 4: the cost

On aleph (RX 9060 XT, RADV) at 1920 × 1080 with a render size of 1280 × 720 (2/3 scale), 4 alternating runs each, with `tools/ab-timing` ([results/merged-timing-deck.txt](results/merged-timing-deck.txt), [results/merged-timing-cabin.txt](results/merged-timing-cabin.txt)). The share table, in ms of the median run, against the budget of 8.6 ms ([results/merged-shares.txt](results/merged-shares.txt)):

| Scene | Tree | Span | Probes | Reflections | Shadows | Direct light | FSR | The rest |
|---|---|---:|---:|---:|---:|---:|---:|---:|
| Deck | main | 9.29 | 3.43 | 0.87 | 1.79 | 0.53 | 0.54 | 2.13 |
| Deck | #253 | 9.35 | 3.62 | 0.75 | 1.79 | 0.53 | 0.55 | 2.11 |
| Exit cabin | main | 9.17 | 3.62 | 0.88 | 0.85 | 0.71 | 0.57 | 2.54 |
| Exit cabin | #253 | 9.13 | 3.80 | 0.65 | 0.85 | 0.71 | 0.58 | 2.55 |

The deck's spans differ by +0.06 ms, and their runs overlap. The cabin's differ by −0.04 ms. The probes' integration, which now reads 9 cells for each of up to 9 probes, costs 0.18 to 0.19 ms more. The reflection rays cost 0.10 ms less on the deck and 0.21 ms less in the cabin, because the surfaces from roughness 0.25 up trace no rays. Main is over the budget by 0.6 to 0.7 ms before this change.

Under the probes no opaque surface reads the map's light: the composite, a walk's miss and every history's fallback for a pixel without a sample take `sceneIndirectLight`. The maps keep their geometry, which glass and the forward passes still read. #261 removes it.

## The faults that remain

The far ground in the hull's shadow. P reads 2 to 30 times the trace's light there at the hand-over measurements' roughness, and 1.5 to 2.5 times at roughness 0.4 to 0.8 on main with #249 (criterion 1). The trace is near black (0.04 to 0.2 against about 2 on the lit floor), and in the picture the excess is a light haze near the pillar.

![The ground under the hull at frame 75: main 0.38, P 0.38 (top), main 0.25, P 0.25 (bottom)](pictures/hull-shadow-frame75.jpg)

Two first guesses were wrong:

- The read of cells below the floor's horizon does not bring the sunlit ground in. A probe's ray below its surface meets the surface itself (`AFloorUnderARoofReflectsNoneOfTheGlowingGroundThatLiesBelowItsHorizon` holds without a change).
- The spatial filter does not cause it alone. Cells filtered once in place of twice took the excess at 0.25 from 9.5 and 31.7 times to 7.1 and 22.1 times ([results/once-filtered-level.txt](results/once-filtered-level.txt)).

The boots' trail. The walker's boots leave light copies of their outline on the floor for about 8 frames. The trail is in the probes' diffuse light on main and on P alike, so it does not decide the hand-over. In P the reflection shares the probes' temporal history, so it shows the same trail, dark. #260 holds the fault.

![Boarding frame 128 behind the left boot. Rows: main, P at 0.38. Columns: the picture, the probes' diffuse light, the reflection](pictures/boots-frame128-rows-main-P-cols-picture-diffuse-reflection.jpg)
