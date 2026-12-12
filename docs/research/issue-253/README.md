# Rough reflections from their own place (#253)

Issue #253 says that rough reflections must take their light from their own place, and not from the environment map, which holds the light at the eye. This record compares the two designs that the issue names, gives the measurements that chose the hand-over roughness between the reflection rays and the probes, and names the faults that remain.

## Summary

- Design P, the screen probes' own light around the lobe, won over design R, reflection rays at every roughness. Both bring the rough floor's level near the path trace. R cost 2.1 to 2.2 ms more than main, and P's prototype 0.58 ms.
- The production P reads the probes' filtered cells around the lobe's dominant direction, each by its angle to that direction, and mixes toward the probes' irradiance as the lobe widens. The read has no random part.
- The hand-over moved from 0.40 to 0.50 down to 0.15 to 0.25. At the demo's usual roughness of 0.38 and at 0.25, P cut the boarding floor's grain from 0.08 to 0.11 of the mean light to 0.006, and the slow mottle to a third.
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

## The faults that remain

The far ground in the hull's shadow. P reads 2 to 30 times the trace's light there. The trace is near black (0.04 to 0.2 against about 2 on the lit floor), and in the picture the excess is a light haze near the pillar.

![The ground under the hull at frame 75: main 0.38, P 0.38 (top), main 0.25, P 0.25 (bottom)](pictures/hull-shadow-frame75.jpg)

Two first guesses were wrong:

- The read of cells below the floor's horizon does not bring the sunlit ground in. A probe's ray below its surface meets the surface itself (`AFloorUnderARoofReflectsNoneOfTheGlowingGroundThatLiesBelowItsHorizon` holds without a change).
- The spatial filter does not cause it alone. Cells filtered once in place of twice took the excess at 0.25 from 9.5 and 31.7 times to 7.1 and 22.1 times ([results/once-filtered-level.txt](results/once-filtered-level.txt)).

The boots' trail. The walker's boots leave light copies of their outline on the floor for about 8 frames. The trail is in the probes' diffuse light on main and on P alike, so it does not decide the hand-over. In P the reflection shares the probes' temporal history, so it shows the same trail, dark. #260 holds the fault.

![Boarding frame 128 behind the left boot. Rows: main, P at 0.38. Columns: the picture, the probes' diffuse light, the reflection](pictures/boots-frame128-rows-main-P-cols-picture-diffuse-reflection.jpg)
