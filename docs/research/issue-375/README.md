# Issue #375: the impostor captures take their own place's light

Under the screen probes, the environment map holds only the sky since #261. Before this change, an impostor capture still read that map for its ambient light (`impostor_capture.frag`, `NoForwardLight`), so it baked the open sky's light alone.

## How large the fault was

The demo never draws impostors in a scripted or headless run (`ScriptCommand` sets `Impostors = false`). `research-impostors-in-scripts.patch` turns them on with `TERTIUS_R375_IMPOSTORS=1`, for these stills only. Each still ran at its own settled exposure through `tools/gpu-lock.sh --shared` on aleph (RX 9060 XT, RADV).

| Run | Tree |
|---|---|
| Impostors, main before #261 | 9bc2028ae |
| Impostors, main after #261 | c18ae14e2 |
| Geometry, main after #261 (the truth) | c18ae14e2 with impostors off |

`doorway-before-now-geometry.png` shows `scripts/doorway.json`'s still `standing.png`: an outdoor yard under a black sky, whose sunlit floor lights the props by its bounce. The props stand far enough to be impostors.

![Doorway: impostors before #261, impostors after it, geometry](doorway-before-now-geometry.png)

The mean sRGB color of the 20,382 pixels that differ between the runs, all at −9.66 stops:

| Run | Mean sRGB |
|---|---|
| Impostors before #261 | (62, 64, 68) |
| Impostors after #261 | (43, 45, 48) |
| Geometry after #261 | (64, 66, 70) |

The still `inside.png` of the same script gives (67, 64, 63), (49, 48, 49) and (65, 63, 64) over its 18,370 changed pixels. So after #261 the impostors showed about 1.2 stops darker than their geometry. Their shaded faces went nearly black, because the sky-only map holds none of the floor's bounce. Before #261 the map held the floor, and the impostors matched.

The exit cabin (`scripts/exit-cabin.json`) and a short deep-yard walk (`scripts/deep-yard-short.json`) showed no visible impostor fault. The deep yard's stills were identical before and after #261.

## The design

Each impostor capture gets a probe of the forward light pass (#261) at its object's place, and reads it in place of the map (`PreparedScene.AddForwardProbe`, `ImpostorCapture.ForwardLight`).

The probe's cycle of four rays per cell and the captures' cadence agree. A probe's record holds the mean of all four rays of each cell in every frame: an object new to the pass traces all four, and one that the last traced frame had keeps three of them. So a capture never bakes one ray's noise.

The order of the frame was the real constraint. The captures ran before the G-buffer pass, and the forward light pass runs after the screen probes, which ready the cache that its hits read. The capture pass now runs after the exposure pass, among the fixed-cost passes after the render size, and the next frame draws each capture. The manager adds a frame's billboards before it records the frame's captures, so a recapture's frame draws the tile's previous capture with the axes it was taken with.
