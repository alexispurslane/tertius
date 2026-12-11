# The shuttle's boarding frame at its neighbors' cost (#240)

In the shuttle walk on the scene demo-surface, the camera's frame hands off from the surface frame to the shuttle frame between ticks 473 and 474 (#237). After #237 the boarding frame still cost more than its neighbors, on the GPU and on the CPU. This work removes the renderer's part of that excess. The CPU's first-call JIT of the boarding's code paths is issue #245.

No Unreal Engine source code was read or used for this work.

## What the boarding frame did on main

- The environment maps per frame refreshed the maps at and above the change: 12 faces and 2 prefilters, where a neighbor draws 1 face and 1 prefilter.
- The local shadow tiles named the camera's frame in each tile's record, so every tile was drawn again.
- The chain grew from 3 maps to 4, longer than ever before. `EnvironmentMap.Grow` waited for the device, made new images and erased every map.

## What the boarding frame does now

- A map keeps the content of the map drawn for the same frame when the frame below is the same, or when the old map had no frame below it. The camera's map takes the old camera map when the hand-off kept the camera's axes. So the boarding draws only its in-turn face. ARCHITECTURE.md, "Which faces a frame draws", gives the rule.
- A tile's record names the light, the aim and the casters relative to the light, and no camera frame. So a hand-off that keeps the casters' places from the lights keeps every tile.
- A growth makes the new images without a device wait. The frame that grows them copies the kept maps out of the old images, and the old images retire through the deferred releases once that frame is done.

## The boarding frame's time

The script [board.json](../issue-237/board.json) films 16 frames across the hand-off at 1920 × 1080, at the headless default render scale of 2/3, with `--in-flight 2` (ARCHITECTURE.md, "GPU timings"). Each run held the exclusive GPU lock on aleph (RX 9060 XT, RADV). Frame 44 of a run is tick 474. Main is 3a6eeca63, the fix is 1144a7495. Both carried the same uncommitted timing marks.

GPU time in ms:

| Run | Frames 40 to 43 | Frame 44, the boarding | Frames 45 to 47 | Environment faces at 44 | Prefilter at 44 | Local shadows at 44 |
|---|---|---|---|---|---|---|
| main, run 1 | 7.13 to 7.16 | 9.61 | 7.17 to 7.30 | 1.190 | 0.539 | 0.722 |
| main, run 2 | 7.15 to 7.17 | 9.60 | 7.19 to 7.31 | 1.191 | 0.539 | 0.726 |
| main, run 3 | 7.13 to 7.19 | 9.61 | 7.23 to 7.28 | 1.183 | 0.532 | 0.717 |
| fix, run 1 | 7.13 to 7.18 | 7.48 | 7.11 to 7.20 | 0.211 | 0.054 | 0.104 |
| fix, run 2 | 7.15 to 7.18 | 7.42 | 7.11 to 7.21 | 0.210 | 0.054 | 0.103 |

The neighbors' environment faces take 0.009 to 0.057 ms, the prefilter 0.049 to 0.055 ms and the local shadows 0.103 to 0.130 ms. On the fix, the boarding frame's prefilter and local shadows are at their neighbors' level.

The fix's boarding frame still takes 0.21 ms in the environment faces. That is the in-turn face that the schedule draws on that frame: face 2 of the camera's map, slot 20 of 24. A film of 40 frames draws the same face again on frame 68, 24 frames later. There it takes 0.208 ms on main and on the fix, and the frame takes 7.28 and 7.29 ms against 7.00 to 7.06 ms beside it. So the boarding frame costs what any frame that draws that face costs. The copy of the old camera map into the child's map costs nothing that the timer sees: a run without the copy commands also took 0.210 ms.

CPU time of the renderer's draw, from `FrameHistory.Begin` to the submission, in ms:

| Run | Neighbors | Frame 44 | JIT at 44 | Frame 44 less the JIT | Environment planning at 44 |
|---|---|---|---|---|---|
| main, run 1 | 1.06 to 1.12 | 8.69 | 10 methods, 0.39 | 8.30 | 6.23 |
| main, run 2 | 1.18 to 1.78 | 7.86 | 10 methods, 0.52 | 7.34 | 5.02 |
| main, run 3 | 1.09 to 1.57 | 8.78 | 10 methods, 0.38 | 8.40 | 6.34 |
| fix, run 1 | 1.08 to 1.16 | 3.63 | 21 methods, 1.67 | 1.96 | 0.03 |
| fix, run 2 | 1.06 to 1.10 | 3.19 | 21 methods, 1.59 | 1.60 | 0.01 |

On main, the environment planning held the growth's wait for the device. On the fix, the boarding frame less the JIT takes 0.5 to 0.9 ms more than its neighbors, in the batch (0.73 to 0.78 ms against 0.33 ms) and the frame graph (0.38 ms against 0.27 ms). That is the hand-off's own work. The JIT runs the boarding's code paths for the first time, the map moves among them, and issue #245 takes that share. The whole CPU frame, 3.2 to 3.6 ms, is shorter than the GPU frame, 7.4 ms, so with two frames in flight the GPU does not idle.

CPU time of the whole tick: the simulation's tick from its start to the snapshot's publication, plus the renderer's draw, without the wait on the frame slot's fence, in ms:

| Run | Ticks 469 to 473 | The boarding draw (tick 474) | JIT in it | The boarding less the JIT | Tick 475 |
|---|---|---|---|---|---|
| main, run 1 | 1.78 to 1.84 | 15.48 | 127 methods, 5.62 | 9.86 | 2.29 |
| main, run 2 | 1.80 to 2.49 | 15.84 | 127 methods, 6.59 | 9.25 | 2.19 |
| main, run 3 | 1.87 to 2.35 | 15.48 | 127 methods, 5.57 | 9.91 | 1.94 |
| fix, run 1 | 1.79 to 1.93 | 11.52 | 138 methods, 7.81 | 3.71 | 2.02 |
| fix, run 2 | 1.70 to 1.79 | 10.31 | 138 methods, 7.15 | 3.16 | 2.20 |

Less the JIT, the boarding takes 1.4 to 2.0 ms more than its neighbors: the physics hand-off, the frame history's carry and the renderer's work above. With the JIT, the boarding still takes 10 to 12 ms, longer than the GPU frame, so the GPU can idle for a few ms in that frame until #245 removes the first-call JIT.

## The picture

[videos/boarding.mp4](videos/boarding.mp4): main on the left, the fix on the right, at game speed under the automatic exposure. The script [boarding.json](../issue-237/boarding.json) walks the scene to tick 413 and films 180 frames from the `follow-camera`, one per tick. Frame 60 of the film is tick 474, the hand-off.

The step of #102 at the hand-off, at the fixed exposure of −5.043 stops, with [step.py](../issue-237/step.py) and a border of 5%:

| Film frame | 58 | 59 | 60, the hand-off | 61 | 62 | 63 |
|---|---|---|---|---|---|---|
| main, largest step | 34.2 | 28.2 | 30.7 | 28.4 | 29.4 | 36.2 |
| main, mean step | 1.05 | 1.09 | 1.19 | 1.23 | 1.42 | 1.58 |
| fix, largest step | 34.2 | 28.2 | 30.8 | 28.5 | 29.4 | 36.3 |
| fix, mean step | 1.05 | 1.09 | 1.20 | 1.24 | 1.42 | 1.54 |

Neither build steps at the hand-off. After it, the two pictures differ in one place: the ground in the shuttle's shadow is brighter on the fix. Before the hand-off, the camera's map was the surface frame's map, which drew everything, so that ground took the bounce of the white hull. After the hand-off, the surface frame's map leaves out the shuttle (the draw rule). Main redraws that map at once, and its eased light lowers the ground's ambient light over about 20 frames. The fix keeps the old content until the in-turn faces draw the map again. So the fix makes the same change, later. At the fixed exposure, the 99th percentile of the luma difference grows from 2 levels at frame 60 to 33 levels at frame 80, then falls to 9 levels at frame 100 and to 1 level at frame 130. The fix is brighter than main by more than 8 levels on 4.7% of the pixels at frame 80, and darker by more than 8 levels on 0.2%.
