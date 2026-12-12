# Issue #294: the stars' mean under the probes after #279

Since #279 merged, main d702b4210 failed the Rendering test
`EnvironmentLightingTests+ReflectedStars.UnderTheProbesARoughSurfaceReflectsTheStarsMean`. This record shows why the
test failed and why the fix changes the test's read, not the probes' temporal filter.

## The test

A white metal sphere of roughness 0.45 fills a 10° view under the stars, with the screen probes on. Its center reflects
the diagonal of the root axes. The test reads the mean light of the 21 × 21 pixels at the center and compares it with
the stars' mean M in that direction. The read must lie from 0.9 M to 1.1 M. Before this fix, the test read one frame,
the 16th, and its comment said that the probes' temporal filter settles over 16 frames.

## The measure

A scratch test rendered the same scene for 96 frames and read the center on each frame. It ran on main d702b4210 and on
6d3409645, the main just before #279's merge. The data is in `results/center-per-frame.txt`.

![The center's light per frame, main and before #279](pictures/center-per-frame.svg)

| Read | Main d702b4210 | Before #279 (6d3409645) |
|---|---|---|
| Frame 16 alone, the old read | 0.8973 | 0.9027 |
| Mean of frames 16 to 47, the new read | 0.9363 | 0.9382 |
| Mean of frames 17 to 96 | 0.9342 | 0.9360 |
| Standard deviation of frames 17 to 96 | 0.0355 | 0.0310 |
| Lowest frame from 17 to 96 | 0.8309 | 0.8439 |

## What the numbers show

1. The center's light swings from frame to frame by about 3.5% of M in a still scene with a still eye. This swing was
   there before #279. Nine frames fall under 0.9 on both trees: 8, 52, 53, 69, 78, 80, 83, 85 and 93.
2. The 16th frame is one draw of that swing. Before #279 it read 0.9027, 0.3% over the bound. #279 moved it to 0.8973.
3. The two trees match on 81 of the 96 frames. On the other 15, #279's frame is lower on 14 and higher on 1. #279 lets
   the long history blend this frame's light with its rise limited when it leaves the box. A fall has no limit, so a
   dark frame probably enters the long history a little more than before. The mean over the 80 frames fell by 0.2% of
   M, and the standard deviation rose from 3.1% to 3.55% of M.
4. The settle is not slower. From frame 1 to 15 the trees read the same on every frame except frame 8, by 0.0007.

## The fix

The test now reads the mean of the 32 frames from frame 16 on: 0.936 of M on main, against 0.938 before #279. The mean
is what the claim "a rough surface reflects the stars' mean" is about, and it does not depend on which frame of the
swing the read meets. The test still catches the fault that it was written for: at 10 stops more exposure, #258's first
sparkle weight took 16% of M.

The probes' temporal filter does not change, so #279's deck result stays as it was: the deck floor's flicker at 1.12
times the spin-stopped take's, with no region standing out on the flicker map (docs/research/issue-279).

## The swing itself

The swing of 3.5% is at a display level of about 0.09, near black. #276 records that the probes' packed histories lose
precision on light near black, and that may be part of the cause. This record does not test that.

## Verification

The whole Rendering suite in Checked on the fix: 4107 tests, 4096 passed, 0 failed, 11 skipped.
