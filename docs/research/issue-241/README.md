# The boarding into turned axes (#241)

A hand-off changes the camera's frame and leaves the world where it is. Issue #237 kept every history and the probes' hash grid cache across a hand-off, but only while the two frames' axes differed by no more than 10 µrad. A hand-off into turned axes still reset every history and warmed the cache. This work turns the stored directions instead, so a hand-off at any turn of the axes keeps them.

No Unreal Engine source code was read or used for this work.

## The take

The demo has no shuttle parked at a turn, so the takes patch the scene demo-surface with [yaw.patch](yaw.patch). The patch parks the shuttle at a yaw of −90° about the surface's up and turns its boarding stair with it. It also moves the shuttle 20 m along −x from the pole. Without that move, the shuttle's bubble (an ellipsoid along its axes) contains the terminal at that yaw, so the person starts inside the shuttle's frame and never boards it.

The script [turned.json](turned.json) films 120 frames from the `follow-camera`, one per tick, at 1920 × 1080 and the headless default render scale of 2/3. The person boards at 10.333 s of simulated time. That is film frame 59.

Two trees took the same script with the same patch:

| Tree | Commit | The hand-off |
|---|---|---|
| main | 1167fc6bf | resets every history (`reset=True` in the hand-off's log line) |
| this branch | 371f55ccb | resets nothing (`reset=False`) |

## The video

[videos/turned-boarding.mp4](videos/turned-boarding.mp4): main on the left, this branch on the right, at game speed (60 frames per second). The exposure is fixed at −7.09 stops, the automatic exposure's value at the hand-off. The hand-off is at 1 s. On main, the floor and the walker's shadow speckle for a frame, because every history starts over. On the branch, the picture continues.

## The picture's step

The step of a film frame is the measure of #102: the frame less the frame before it, warped onto it by optical flow, both blurred by a Gaussian of 1.5% of the height, in levels of 8-bit luma.

The first measure, with [../issue-237/step.py](../issue-237/step.py) on the whole frame, found its largest step at the walker's boots on most frames. At frame 51 that step was 70.5 levels, and at the hand-off it was 43.8 levels on the branch. The optical flow fails on the moving legs and their shadow. So [step_masked.py](step_masked.py) leaves out the box from (820, 480) to (1760, 1020), which holds the walker and its shadow, and a border of 2% of the height at each edge.

| Film frame | 57 | 58 | 59, the hand-off | 60 | 61 |
|---|---|---|---|---|---|
| main, largest step | 12.3 | 11.6 | 17.1 | 11.0 | 12.8 |
| main, mean step | 0.14 | 0.13 | 0.37 | 0.14 | 0.17 |
| this branch, largest step | 12.3 | 11.6 | 11.2 | 12.8 | 11.5 |
| this branch, mean step | 0.14 | 0.13 | 0.09 | 0.13 | 0.12 |

On the branch, the largest step at the hand-off, 11.2 levels, is smaller than at the frames beside it, 11.6 and 12.8. On main, it is 17.1 levels, on the floor beside the shuttle, and the mean step is 2.8 times the mean step of the frame before it.

## The hand-off frame's time

The same script ran without pictures, with a timestamp after each pass and each step of the probes. Each run held the exclusive GPU lock on aleph (RX 9060 XT). GPU frame 91 is the hand-off. The probe pass is the sum of the probes' steps.

| GPU time (ms) | Frame 89 | Frame 90 | Frame 91, the hand-off | Frame 92 | Frame 93 |
|---|---|---|---|---|---|
| main, the frame | 6.02 | 5.91 | 40.26 | 6.25 | 6.00 |
| main, the probe pass | 2.01 | 1.98 | 33.22 | 1.37 | 1.32 |
| this branch, the frame | 5.92 | 5.88 | 8.99 | 7.59 | 7.24 |
| this branch, the probe pass | 1.96 | 1.98 | 2.04 | 2.09 | 1.98 |

On the branch, the probe pass at the hand-off costs 1.03 times the frame before it. On main, the cold cache's warm-up made it 17 times as much.

The branch's hand-off frame still takes 3.1 ms more than the frame before it. Both trees spend that time:

- The shadow tiles of the key light redraw, because their basis turned: 1.14 ms against 0.20 ms.
- The camera's environment map refreshes, because a copy of the old map does not turn its faces: 0.59 ms against 0.01 ms.

On the 3 frames after the hand-off, the branch's frame takes 0.7 to 1.3 ms more than main's. Passes that this work does not touch, such as the G-buffer, FSR and bloom, take about 1.4 times as long there. This is probably the GPU's clock, as #237 found at its hand-off, but these runs did not record the clock.

## The tests

- `EveryPixelOfAStillSceneFindsItsOwnSurfaceAcrossAHandOffIntoTurnedAxes`: the surface test keeps the history of every pixel of a still scene across a quarter turn. Without the turn of the stored normal, it failed at the first pixel.
- `AChangeOfTheCoordinatesAroundAStillCameraKeepsTheLightOfItsView(TurnedBoarding)`: the light of the view holds within 1%. Before the work, the light fell from 2.502 to 1.618. With the cache's axes left unturned, it fails.
- `AChangeOfTheCoordinatesAroundAStillCameraCostsTheProbesNoMoreThanTheFramesBeforeIt(TurnedBoarding)`: the probe pass at the hand-off costs less than twice the most of the 6 frames before it.
- `AHandOffIntoTurnedAxesSteersTheProbesRaysToWhereTheLastFrameFoundLight`: a glowing panel stands beside a black floor. Only a split cell, whose 4 rays straddle the panel's edge, can hold a part of its light. The hand-off frame holds 183 such cells, against 355 once the steering settles. With the last cell not turned it holds 29, and with the turn reversed it holds 19.
- `FrameHistoryTests`: a quarter turn resets no history, brings the last eye through the surface frame to a millimeter, and turns the last camera and the placements. A turn within 10 µrad keeps the last axes, so the camera's environment map can take the old one.
- `ScreenProbeCacheCarryTests`: a turned carry keeps the cache's fixed point at its place in the world and turns the cache's axes with the frame.
