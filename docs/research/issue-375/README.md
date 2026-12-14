# Issue #375: the impostor captures take their own place's light

Under the screen probes, the environment map holds only the sky since #261. Before this change, an impostor capture still read that map for its ambient light (`impostor_capture.frag`, `NoForwardLight`), so it baked the open sky's light alone.

## Stills before and after the fix

The demo turns impostors off in a scripted or headless run (`ScriptCommand` sets `Impostors = false`). `research-impostors-in-scripts.patch` turns them on with `TERTIUS_R375_IMPOSTORS=1`, for these measurements only. Each still ran at its own settled exposure through `tools/gpu-lock.sh --shared` on aleph (RX 9060 XT, RADV).

| Run | Tree |
|---|---|
| Impostors, main before #261 | `9bc2028ae` |
| Impostors, main after #261 | `c18ae14e2` (identical on `21891928a`) |
| Impostors, this branch (#375) | `834ddc3d9` |
| Geometry, main after #261 (the truth) | `c18ae14e2` with impostors off |

### Doorway yard (`scripts/doorway.json`)

`doorway` is an outdoor yard under a black sky, where the sunlit floor lights the blue person box and the brown door by its bounce. Both props stand far enough to draw as impostors. All four runs settle at −9.66 stops for `standing.png` and `inside.png`.

![Doorway standing: impostors before #261, impostors after it, geometry](doorway-before-now-geometry.png)

![Doorway standing after the fix: impostors on main, impostors on branch #375, geometry](doorway-standing-main-branch-geometry.png)

![Doorway inside after the fix: impostors on main, impostors on branch #375, geometry](doorway-inside-main-branch-geometry.png)

Mean sRGB color over the changed pixels (20,382 pixels in `standing.png` and 18,370 pixels in `inside.png`, defined by `max(|before #261 - main after #261|) > 16`):

| Run | `standing.png` mean sRGB | `inside.png` mean sRGB |
|---|---|---|
| Impostors before #261 (`9bc2028ae`) | (62, 64, 68) | (67, 64, 63) |
| Impostors on main (`21891928a`) | (43, 45, 48) | (49, 48, 49) |
| Impostors on branch #375 (`834ddc3d9`) | (66, 68, 72) | (66, 64, 64) |
| Geometry truth (`c18ae14e2`) | (64, 66, 70) | (65, 63, 64) |

On `main`, the impostors dropped about 1.2 stops darker than their geometry and their shaded faces went nearly black, because the sky-only map held none of the floor's bounce. On this branch, the impostors match their geometry within 1 to 2 sRGB levels (under 0.1 stops).

### Closed interior (`scripts/demo-surface.json`, `terminal.png`)

In the closed terminal hall (`terminal.png`, settled exposure −4.85 stops on every run), the two ceiling light housings draw as impostors. Over their 3,446 changed pixels:

![Terminal ceiling fixtures: impostors on main, impostors on branch #375, geometry](terminal-fixtures-main-branch-geometry.png)

| Run | `terminal.png` ceiling fixtures mean sRGB |
|---|---|
| Impostors before #261 (`9bc2028ae`) | (87, 85, 79) |
| Impostors on main (`21891928a`) | (49, 46, 40) |
| Impostors on branch #375 (`834ddc3d9`) | (107, 105, 98) |
| Geometry truth (`c18ae14e2`) | (85, 82, 75) |

On `main`, the ceiling housings fell about 1.8 stops darker than geometry. On this branch, they take the hall's bounce light from their own place (about 0.65 stops brighter than geometry because an impostor capture applies no screen-space contact occlusion in the crease against the ceiling).

The exit cabin (`scripts/exit-cabin.json`) and the short deep-yard walk (`scripts/deep-yard-short.json`) showed no visible impostor light fault.

## Boil heatmaps

Each heatmap shows one settled frame of `main` (`21891928a`) on the top left and this branch (`834ddc3d9`) on the top right, each at its own settled exposure with impostors on. Below each frame sits the per-pixel RMS deviation (in sRGB 0..255 luminance levels) from that pixel's 61-frame centred running mean, computed over lossless still frames. Brighter means more boil.

![Doorway standing boil heatmap: main left, branch #375 right](doorway-standing-boil-heatmap.png)

![Terminal hall boil heatmap: main left, branch #375 right](terminal-boil-heatmap.png)

| Scene | Measured frames | Frame RMS (`main` -> `branch`) | Frame p99 (`main` -> `branch`) | Changed impostor pixels RMS (`main` -> `branch`) | Changed impostor pixels p99 (`main` -> `branch`) |
|---|---|---|---|---|---|
| `doorway` standing (−9.66 stops) | 150 | 0.624 -> 0.621 | 0.95 -> 0.91 | 0.814 -> 0.742 | 2.44 -> 1.24 |
| `demo-surface` terminal (−4.82 stops) | 90 | 0.663 -> 0.660 | 1.69 -> 1.65 | 2.416 -> 1.706 | 13.03 -> 7.60 |

Neither scene adds boil on the impostors.

## Cost on aleph at 2/3 render scale

Matched interleaved A/B runs (`tools/ab-timing/ab_run.sh`, 5 runs per tree, `1920x1080` at 2/3 render scale, `TERTIUS_R375_IMPOSTORS=1` in both trees, `main` `21891928a` against `branch` `834ddc3d9`):

| Scene | `main` median (ms) | `branch` median (ms) | Delta | Runs separated |
|---|---|---|---|---|
| Deck (`scripts/temporal-upscale-timing.json`) | 8.705 (spread 0.047) | 8.636 (spread 0.054) | −0.068 ms (−0.8%) | Yes |
| Exit cabin (`scripts/ter-kh4g-cabin-timing.json`) | 9.806 (calm runs 9.744, 9.768, 9.806) | 9.654 (spread 0.177) | −0.152 ms (−1.6%) | Yes |

Moving the capture pass after exposure reduced G-buffer time (`0.537 -> 0.479 ms` on the deck, `0.734 -> 0.580 ms` in the exit cabin). `forward light` moved by `+0.001 ms` on the deck (`0.147 -> 0.148 ms`) and `impostor captures` by `+0.002 ms` (`0.000 -> 0.002 ms`).

## The design

Each impostor capture gets a probe of the forward light pass (#261) at its object's place, and reads that probe in place of the environment map (`PreparedScene.AddForwardProbe`, `ImpostorCapture.ForwardLight`).

The probe's cycle of four rays per cell and the captures' cadence agree. A probe's record holds the mean of all four rays of each cell in every frame: an object new to the pass traces all four, and one that the last frame had keeps three of them. A frame with no forward objects and no puffs clears `ForwardLightPass.lastSlots`, so a returning object or a later recapture never reuses rays from an earlier frame. So a capture never bakes one ray's noise or stale rays.

The order of the frame was the real constraint. The captures ran before the G-buffer pass, while the forward light pass runs after the screen probes, which ready the cache that its hits read. The capture pass now runs after the exposure pass, among the fixed-cost passes after the render size, and the next frame draws each capture. The manager adds a frame's billboards before it records the frame's captures, so a recapture's frame draws the tile's previous capture with the axes it was taken with, and `QueueCapture` treats `CapturedFrame == Frame - 1` as drawable so a fast-turning object draws as an impostor from its second frame.
