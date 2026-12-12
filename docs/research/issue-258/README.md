# A still glossy floor that follows moving objects (#258)

Issue #258 says that the boarding floor's reflections grain, mottle and trail moving objects. This record gives the situation check of the denoisers that the fix may borrow from, the measures on main, the fix and its acceptance measurements.

## Terms

- The ray band is the roughness below 0.25, where the screen tracer's reflection rays give the reflection: rays alone below 0.15, and a blend of rays and the probes' reflection from 0.15 to 0.25 (#253's hand-over). At and above 0.25, the probes' reflection (design P of #253) gives it alone. The demo's usual roughness of 0.38 lies in P now.
- A frame's error is its light less the settled light of its pose: the light after 64 still frames at the same eye. The true detail of the reflection drops out of it.
- The grain is the mean departure of each pixel's error from the error's mean over its 5 × 5 pixels: #257's fine measure, made on the error.
- The mottle is the mean change, over 4 frames, of the error's mean over 15 × 15 pixels: the slow boil of #219.
- Both divide by the settled floor's mean light.
- The lag is how many frames of the motion the light-weighted middle column of a moving block's reflection stays behind the middle column of the block itself, less the same offset with the block held still.

## The situation check of the denoisers

The fix may borrow from one denoiser only after its situation matches ours. Ours is at most 1 reflection ray per pixel, one ray per 2 × 2 block once a history settles, below roughness 0.25, on an RX 9060 XT at 2/3 render scale, with FSR 3 after it. The denoise has 0.3 to 0.5 ms of the 8.6 ms frame. Only documents, papers and MIT code were read. No Unreal Engine source was read.

| Denoiser | Made for | Rays per pixel | Hardware and cost | Applies to us? |
|---|---|---|---|---|
| AMD FidelityFX reflection denoiser (FFX DNSR), with SSSR or hybrid reflections | Glossy screen-space or hardware reflections below roughness 0.2, with an environment map above it | 1 ray per 2 × 2 quad (0.25 per pixel) by default, up to 4 per quad where variance is high | DX12 and Vulkan, RDNA era. No published time. By its tap count, 0.2 to 0.4 ms at 720p (an estimate) | Yes. It is the closest match: the same band, the same ray rate and the same class of GPU. MIT license. |
| Frostbite SSSR (Stachowiak, 2015) | Screen-space reflections on PS4 at 1600 × 900 | 1 ray per half-resolution pixel (0.25 per pixel), 4 resolve samples | 2.19 ms in all on PS4 | In part. Tertius already reuses rays across blocks. The sampling bias toward the mirror direction is worth a trial. |
| NVIDIA NRD ReBLUR and ReLAX | Ray-traced diffuse and specular light on RTX GPUs. ReLAX expects clean input of many rays per pixel. | 1 ray per pixel at full resolution is best, 0.5 per pixel works | Diffuse and specular at 1440p on an RTX 4080: 2.55 to 3.25 ms | No as a whole: over the budget. Two published ideas apply: a linear history weight capped by roughness, and a kernel sized by hit distance. |
| SVGF and A-SVGF | Path tracing at 1 path per pixel | 1 per pixel at full resolution | 4.4 ms at 720p (SVGF, Titan X Pascal). A-SVGF over 2 ms at 1080p | No. Their own papers say that they blur glossy reflections, and they cost several times the budget. |
| EA SEED PICA PICA | Ray-traced reflections at 1080p on Turing | 0.25 per pixel at half resolution | 1.45 ms with the tracing on Turing | In part: its sparkle clamp of the new sample. |

### How FFX DNSR keeps a reflection still and quick

1. Reproject. It reprojects the history by the reflected hit's own point, where the normal and the roughness match, and else by the surface's motion. It caps a pixel's history at `max(8, 32·(1 − exp(−100 r)))` frames, where r is the roughness.
2. Prefilter. It averages 15 taps over 7 × 7 pixels, weighted by normal, depth and closeness to the mean light of the pixel's 8 × 8 tile.
3. Temporal. It clips the history to the box of the prefiltered signal's mean ± its spread, both over 9 × 9 pixels. Before it blends, it clips the new sample to the tile mean ± the spread: the sparkle clamp.

The point that matters for #258 is step 3's box. Tertius builds its clamp box from the raw neighbours of one noisy ray, so the box is wide and stale light passes it: the trail. A box from the prefiltered signal is narrow, so it rejects stale light in 1 or 2 frames.

### What Tertius already has

- The resolve of #255 weighs each fitting ray by the pixel's own BRDF over its own density (`screen_trace_resolve.comp`, `weighedRayOf`). It divides by the count of the rays, not by the sum of their weights. Frostbite found the sum of weights better.
- The history reprojects the reflection by the hit distance (`screen_trace_resolve.comp` stores it with the sample), as FFX's first choice does.

## The measures on main with #253 (e5f68b7a2)

The tests are in `tests/Tertius.Rendering.Tests/GlossyFloorRenderTests.cs`. The renderer is the demo's: `ScreenTrace.Default`, the screen probes, and a fixed exposure of 0 stops, at 640 × 360. A white metal floor shows only its reflection.

### Grain and mottle under a walking eye

The eye walks at 1.4 m/s toward a glowing doorway that stands on the floor 8 m ahead, with two small bright lamps beside it. The measures read the floor nearer than the doorway at frames 48, 52 and 56. The bound is the same walk over the floor of roughness 0.6.

| Roughness | Band | Grain | Mottle |
|---|---|---|---|
| 0.1 | Rays alone | 0.029 | 0.018 |
| 0.2 | Blend | 0.027 | 0.097 |
| 0.38 | P alone | 0.0067 | 0.175 |
| 0.6, the bound | P alone | 0.0065 | 0.106 |

The rays grain 4.5 times as much as the bound. The mottle grows with the share of P in the reflection: 0.018 from the rays alone, 0.175 from P at 0.38. P at 0.38 grains as P at 0.6 does, but mottles 1.6 times as much. The bound itself mottles at 0.106 of the mean light under the walk, so a floor under the bound can still show a boil. The same values came back on a second run.

### The lag of a moving reflection

A glowing block 1 m wide slides at 2 m/s, the speed of a walker's boot, across the floor 6 m ahead of a still eye.

| Roughness | Band | Lag, frames | Lag under FSR 3, frames |
|---|---|---|---|
| 0.1 | Rays alone | 3.8 | 4.5 |
| 0.2 | Blend | 5.4 | |
| 0.38 | P alone | 7.9 | 8.3 |
| 0.6 | P alone | 9.3 | |

Every case fails the bound of 2 frames. The probes' reflection lags most: its light comes from the probes' cache and their per-pixel temporal filter, and neither knows that the block moved. So criterion 2 needs a change in P as well as in the ray band.

## The fix

The demo's floor of roughness 0.38 lies in P, so the fix is a change of P's per-pixel temporal filter and of the probes' marks of moving objects. The ray band below 0.25 keeps main's rays (see "The ray band").

- Two histories per light. Each of the probes' two lights per pixel, the diffuse irradiance and the reflection, keeps a long history of at most 48 frames and a short one of at most 4. The short one's display level and its noise over time give a box of ± 3 times the noise. Where the long history leaves the box, the light changed, and the long history moves to the box's edge and holds 4 frames. One frame raises the short history at most to twice its level and 0.02, so a lamp's sparkle does not cut the long history (THE BOX in `screen_probe_temporal.comp`).
- The sparkle weight. The probes' spatial filter counts each cell by 1 / (1 + its display level). Without it, the metal floor under two lamps boiled at 0.058 against 0.033, and the walk's mottle at 0.38 was 0.123 against 0.059.
- The moved hits. A probe ray finds new light where its hit moved apart from the probe's own surface faster than the box follows: by more than 10⁻³ rad per frame as the eye sees the light move (THE MOVED HITS in `screen_probe_trace.comp`). Each ray instance holds its step back, the map from a point's place of this frame to its place of the last frame. A light that reads new light holds 2 frames, and for 3 frames after.

### The orbit ceiling and the motion groups

An earlier version of the moved marks gathered the instances that took the same rigid step into motion groups, and a ray that met an instance of another group than its probe's surface found new light. On #219's orbit ceiling take, that boiled at 1.852. The orbit's cabin moves with the camera, and the Sun, the Earth and the Moon are ray instances that stand still in the world. Every ray that met the Earth through a window counted as new light in every frame. The Earth turns at most about 3 · 10⁻⁴ rad per frame past the cabin, which the box follows. With the moved hits, the ceiling boils at 0.491. `AFloorThatTurnsSlowlyPastAStillDoorwayBoilsLittle` holds the case: the groups boiled its matte floor at 0.23 and its metal floor at 0.31, the moved hits at 0.034.

## The acceptance measurements

Taken on the branch's head, with main at 9b2bdf1ca.

| Criterion | Measure | Main | Fix | Bound |
|---|---|---:|---:|---:|
| 1 | Grain at 0.38 (walk) | 0.0067 | 0.0075 | 0.0081, the fix at 0.6 |
| 1 | Mottle at 0.38 (walk) | 0.175 | 0.059 | 0.065, the fix at 0.6 |
| 2 | Lag of the moving block's reflection at 0.38, frames | 7.9 | 0.15 | 2 |
| 2 | The same under FSR 3, frames | 8.3 | 0.40 | 2 |
| 3 | Level under the hull, frame 75, over the trace's mean (band p10 0 to p90 0.556) | 0.472 | 0.208 | inside the band |
| 3 | Level under the hull, frame 125 (band 0 to 0.129) | 0.334 | 0.116 | inside the band |
| 3 | Level on the terminal, frame 75 (band 0.561 to 4.344) | 2.683 | 1.589 | inside the band |
| 3 | Level on the terminal, frame 125 (band 0.055 to 2.323) | 0.837 | 0.555 | inside the band |
| 4 | #219's orbit ceiling, 7-window boil | 1.148 | 0.491 | 0.940 |
| | #243's airlock, frames to stay under 2% | 164 | 160 | |

Main's grain, mottle and lag are those of "The measures on main with #253". The fix grains a little more than main at 0.38, 0.0075 against 0.0067, and at 0.6, 0.0081 against 0.0065. This record does not measure why. The fix mottles a third as much as main. Main's level is #253's P at 0.38 (`p` of #253's `lvlH.py`), which main holds. The terminal's level falls to 0.67 to 0.68 of the trace's mean: the sparkle weight takes some of the mean of bright cells that differ. It stays inside the band. The review found the two moved marks swapped between the diffuse light and the reflection. Every number in the table was measured after that fix, except the grain and mottle, which the swap did not change (the tests read 0.0075 and 0.0585 on both sides of it).

![The floor crop at frame 75: main on the left, the fix on the right](pictures/floor-crop-frame75-main-left-fix-right.jpg)

[videos/boarding-floor-crop-main-left-fix-right.mp4](videos/boarding-floor-crop-main-left-fix-right.mp4) shows the floor crop at game speed, main on the left and the fix on the right. [videos/boarding-main-left-fix-right.mp4](videos/boarding-main-left-fix-right.mp4) shows the full frame at half size. Main's walker leaves a speckled ghost behind the boot that lifts. The fix leaves a smaller and fainter speckle at the heel, which this record does not trace to its pass.

### Cost

`tools/ab-timing` on aleph's RX 9060 XT, 5 runs per tree, the deck take at 1920 × 1080, against main 70ed31b74: the fix takes 9.041 ms against 8.687 ms, 0.354 ms or 4% more, and every run differs. The probes' temporal filter takes 0.21 ms more, for its two histories, the integration 0.06 ms, for the diffuse light's moved mark, and the rays 0.03 ms. The trace first tested its hits after their light, which held the test's values live through the hit's light and cost the rays 0.29 ms. Tested before the light, it costs 0.03 ms. A record of 16 bytes per pixel instead of 32, with the short diffuse history in a shared-exponent word, failed the stars test: that word's least step is 6 · 10⁻⁸, about a tenth of the stars' light in physical units.

## The ray band

The band below 0.25 keeps main's rays and their grain: 0.029 at 0.1 and 0.027 at 0.2 by the walk's measure. A trial of a prefilter after FFX DNSR's, a weighted mean of the resolved samples over the lobe's blur with the sparkle weight and a fast history of 1 frame, left it at 0.032 at 0.1 and cut it to 0.020 at 0.2, far from P's 0.008. The issue's criteria hold on the boarding floor at 0.38, which P gives, so the ray band is left to a later issue.
