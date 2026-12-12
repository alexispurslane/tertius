# The shuttle's boarding without a warm-up (#237)

In the shuttle walk on the scene demo-surface, the camera's frame changes from the surface frame to the shuttle frame between ticks 473 and 474. This is a hand-off: the coordinates change, and the world does not. On main at a8e4dce50, the hand-off reset every history of the renderer, and the probes' hash grid cache started over. The cold cache then ran the warm-up of #234 inside the frame. This work keeps every history and the cache across a hand-off, so no warm-up runs.

No Unreal Engine source code was read or used for this work.

## The video

[videos/boarding.mp4](videos/boarding.mp4): main on the left, this branch on the right, at game speed under the automatic exposure. The script [boarding.json](boarding.json) walks the scene to tick 413 and films 180 frames from the `follow-camera`, one per tick. Frame 60 of the film is tick 474, the hand-off. On main, the walls beside the door mottle and brighten for a few frames after the hand-off. On the branch, the picture continues.

## The hand-off frame's time

The script [board.json](board.json) films 16 frames across the hand-off at 1920 × 1080, at the headless default render scale of 2/3, with a timestamp after each pass and each step of the probes. Each run held the exclusive GPU lock. Frame 44 of a run is tick 474.

| GPU time (ms) | Frame 42 | Frame 43 | Frame 44, the hand-off | Frame 45 | Frame 46 |
|---|---|---|---|---|---|
| main, the frame | 7.18 | 7.14 | 67.59 | 8.20 | 7.82 |
| main, the probes' rays | 1.43 | 1.45 | 56.39 | 1.64 | 1.45 |
| this branch, the frame | 7.17 | 7.16 | 13.35 | 10.01 | 7.88 |
| this branch, the probes' rays | 1.43 | 1.45 | 2.26 | 2.21 | 1.64 |

The warm-up is gone: the hand-off frame is 54 ms shorter, and only the first frame of the run starts the cache cold. The hand-off frame still takes 6 ms more than its neighbors, as it did on main outside the probes' rays (11.2 ms against 5.7 ms). The excess has two causes, and neither is in the probes. Issue #240 holds them.

1. The GPU's clock. The CPU delivers the hand-off frame about 7 ms late: 5.5 ms more lies between the renderer's frames, and 1.7 ms more in the renderer's preparation. The GPU idles, and its shader clock falls from about 3,100 MHz to about 100 MHz. The next 25 ms run at about 2,000 MHz, so most passes of frames 44 and 45 take 1.5 times as long, the tone map and FSR among them. The probes' rays rise by about the same factor, from 1.45 ms to 2.26 ms, so at a steady clock the probes cost no more at the hand-off than before it.
2. New work of the environment chain: in frame 44, the environment faces take 1.61 ms, the prefilter 0.81 ms and the local shadows 1.09 ms, against 0.01, 0.05 and 0.10 ms before. These times are at the low clock.

## The picture's step

The step of a film frame is the measure of #102: the frame less the frame before it, warped onto it by optical flow, both blurred by a Gaussian of 1.5% of the height, in levels of 8-bit luma. [step.py](step.py) computes it. The takes use a fixed exposure of −5.043 stops, the exposure that the automatic exposure reached at the hand-off. A border of 5% of the height is left out at each edge, because the optical flow fails at the image's edge.

| Film frame | 57 | 58 | 59 | 60, the hand-off | 61 | 62 | 63 |
|---|---|---|---|---|---|---|---|
| main, largest step | 40.3 | 34.2 | 28.2 | 42.7 | 29.2 | 31.7 | 38.8 |
| main, mean step | 0.90 | 1.05 | 1.09 | 4.90 | 1.83 | 1.94 | 1.66 |
| this branch, largest step | 40.3 | 34.2 | 28.2 | 30.7 | 28.4 | 29.4 | 36.2 |
| this branch, mean step | 0.90 | 1.05 | 1.09 | 1.19 | 1.23 | 1.42 | 1.58 |

On the branch, the mean step at the hand-off lies between the steps of the frames beside it. The largest step, 30.7 levels, is 2.3 levels above the frames just beside it and inside the range of the five frames on each side, 16.8 to 43.7. On main, the mean step at the hand-off was 4.5 times the step before it, and the next 3 frames kept a mean step of 1.66 to 1.94, against 1.23 to 1.58 on the branch. In both takes the mean step then stays at 1.7 to 1.8 from frame 64 to frame 67, because the view moves faster there.

## The model

A hand-off changes the frame of the coordinates and leaves the world where it is. So nothing that holds the world needs to start over. It needs the change of coordinates.

- Each frame of the camera's chain carries its origin from the render origin in doubles, now and at the tick before (`RenderChainFrame.Origin`, `PreviousOrigin`).
- The frame history keeps the last camera's chain. At a hand-off, it finds the nearest frame that both chains hold, and takes the last eye through it: the turn of that frame's axes, and the last eye's place from this eye. The last camera and the placement rows turn with it. The motion vectors, the surface test and every history then continue.
- The probes' cache names its cells by places from a fixed point in the camera's physics home. The point keeps its place in the world: its new coordinates are the last eye's place in them plus the point's place from the last eye. The cells keep their names and their light. A shift of the home's origin is the same change of coordinates, so it also keeps the cache now.

The histories keep directions in the axes of the last camera's frame, such as each pixel's normal in the surface history and the lattice of the probes' cache, and none of them turns. So a hand-off keeps the histories only while the axes turn by no more than 10 µrad. A hand-off into turned axes, such as into a shuttle parked at a yaw to the surface, resets every history and warms the cache, as before. The shuttle's frame has the surface frame's axes. Turning the kept directions is left for later work. Issue #241 later turned them: see [../issue-241/README.md](../issue-241/README.md).

## The tests

- `AChangeOfTheCoordinatesAroundAStillCameraCostsTheProbesNoMoreThanTheFramesBeforeIt` (boarding and home shift): the probe pass at the change takes less than twice the most of the 6 frames before it. Without the carry it took 1.6 ms against 0.12 ms, because the warm-up ran.
- `AChangeOfTheCoordinatesAroundAStillCameraKeepsTheLightOfItsView` (boarding and home shift): the light of the view stays within 1% across the change. A carry with a sign error, which names the cells 1 m off, lost 5%.
- `FrameHistoryTests`: a hand-off into a frame under the last one resets no history, the last eye comes through the shared frame in both directions, a turn of 8 µrad about x across a lever of 6,371 km gives the last eye to 1 mm and turns the last camera and the placements, a quarter turn resets every history, and two chains that share no frame reset every history.
- `ScreenProbeCacheCarryTests`: the carried fixed point names the same place in the world while the eye moves 0.32 m in the draw of the change.
- `RenderSnapshotChainTests`: the builder gives each chain frame its origin from the render origin, and a frame that moved carries its last origin.
