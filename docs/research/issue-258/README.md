# A still glossy floor that follows moving objects (#258)

Issue #258 says that the boarding floor's reflections grain, mottle and trail moving objects. This record gives the situation check of the denoisers that the fix may borrow from, and the measures and RED tests of the issue's Expected section.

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
