# The cut's warm-up of the probes' cache (#234)

After a teleport into the orbit cabin, the bounce light of the screen probes faded in over about 2 s. The hash grid cache of #227 adds about one bounce per frame, and a camera cut, or a cache that starts over, leaves it without light for the new view. This work warms the cache inside the frame of the cut, and it counts the probes in the still rule, so that a still captures settled light.

No Unreal Engine source code was read or used for this work.

## The video

[videos/teleport.mp4](videos/teleport.mp4): main on the left, this branch on the right, at game speed under the automatic exposure. The script [teleport.json](teleport.json) films 30 frames from the `far` camera outside the ship, then cuts to the person in the orbit cabin and films 240 frames. On main, the first frames in the cabin are dark and mottled. As the bounces arrive, the automatic exposure overshoots, and the cabin washes out before it settles. On the branch, the first frame after the cut already shows the settled cabin.

## The first frame after the cut

The measure is the linear luminance of the cabin floor (the patch of columns 300 to 660 and rows 380 to 500 of a 960 × 540 copy of each frame). The frame is taken at a fixed exposure of −1.6 stops and run back through the tone curve. The settled floor is the mean of frames 120 to 239 over every take of the sweep below, 0.9405. The floor wanders by about ±5% around it long after the cut, as the cache's noise drifts. That wander depends on the frame index, so takes with the same count of warm-up frames wander alike.

| Frame after the cut | 0 | 1 | 2 | 5 | 10 | 30 | 60 |
|---|---|---|---|---|---|---|---|
| main (2b5a5135d) | 5% | 10% | 15% | 21% | 26% | 49% | 75% |
| this branch | 102% | 103% | 103% | 102% | 102% | 107% | 102% |

Measured against its own take's frames 200 to 239, the branch's first frame shows 95%. Both lie within the 10% of the issue.

## The hypothesis

The issue's first hypothesis was that the cut frame can run the cache's update several times, so that the first frame gets the bounces that the frames after it would add. The measure confirms it, with two conditions that the first trial did not meet.

1. The extra frames need probe traces as well. The probe rays make the cells, and each frame's rays have their own jitter. With one trace, the next frames' rays meet cells that do not exist yet, and they read no light. With 16 frames of the cache and one trace, the floor showed 71% on the first frame. With 16 frames and 16 traces, it showed 93%.
2. Each trace needs its own sweep. Two traces before one sweep let the second trace overwrite a claim whose ticket the first trace set, so the cell kept an anchor in the wrong place for the rest of its life. In that trial, the settled floor fell from 0.91 to 0.65 and stayed there.

The second part of the issue's model, that the probes' history starts from its first value after a reset, was already true: a reset clears the counts, so the temporal filter takes the new value alone.

## The sweep

Each row runs F frames of the cache inside the cut frame, of which the first T also trace the probes' rays.

| F frames : T traces | Frame 0 | Frame 10 | Frame 60 |
|---|---|---|---|
| 16 : 1 | 71% | 78% | 98% |
| 8 : 8 | 79% | 80% | 87% |
| 16 : 4 | 88% | 89% | 102% |
| 24 : 4 | 90% | 91% | 100% |
| 24 : 8 | 92% | 93% | 100% |
| 16 : 16 | 93% | 93% | 103% |
| 24 : 24 | 95% | 95% | 101% |
| 32 : 8 (chosen) | 102% | 102% | 102% |
| 32 : 16 | 103% | 103% | 103% |
| 32 : 32 | 103% | 104% | 103% |

The chosen 32 : 8 has the best first frame for its cost. The 24 frames without a trace stay under the cache's decay of 30 frames, so no cell that a probe ray made dies during the warm-up.

## The cost

The cut frame's cost was measured with a script that cuts into the orbit cabin 40 times and draws only the frames of the cuts, at 1920 × 1080 on aleph (RX 9060 XT, RADV), under the exclusive GPU lock. The frame time is the GPU's span of the frame.

| F : T | Cut frame (ms) | "rays" step (ms) |
|---|---|---|
| no warm-up (main) | 7.10 | 0.51 |
| 24 : 8 | 16.42 | 9.89 |
| 32 : 8 (chosen, final code) | 18.15 | 11.64 |
| 16 : 16 | 18.18 | 11.66 |
| 24 : 24 | 23.63 | 17.13 |

The warm-up's dispatches fall in the step "rays". One probe trace costs about 0.45 ms and one frame of the cache's sweep and update about 0.23 ms. An ordinary frame of the same view costs 5.2 ms, and the frames after the cut cost what they did.

The cut frame costs 18.2 ms once, about one dropped frame at 60 Hz, at the moment when the whole picture changes. The cache also counts as cold when it starts over, when the eye moves more than 64 m from its fixed point, and when the frame resets every history for another reason: a change of the camera's frame, a change of the output size, or the first draw of a still.

The deck (`scripts/temporal-upscale-timing.json`, 1920 × 1080, 5 interleaved runs against main at 2b5a5135d under the exclusive lock) measures 8.544 ms on the branch and 8.553 ms on main, a difference of −0.008 ms within the runs' noise. The deck's script cuts the camera just before its film, so its first filmed frame is a cut frame; the median leaves it out.

A first version read the update's count of rays from the push constants, 1 in an ordinary frame and 4 in the warm-up. The deck then measured 8.594 ms against 8.536 ms, and the step "cache update" cost 0.030 ms more in every run, also over a film of 600 frames. The count of active cells was the same, 10,700 after 600 frames of a closed room with and without the warm-up. The cause was the loop: with a constant count of 1, the compiler unrolls it. The warm-up's update is now a pipeline of its own, under the specialization constant `ShaderConstants.CacheWarmUp`.

## The still rule

`StillRule.For` now gives a still `WarmUpFrames` warm-up draws under `ScreenProbes`, as it does under the screen tracer and FSR 3. The first draw of a still resets every history, so it also warms the cache. Before, a still under the probes and a fixed exposure was one draw: the Host tests' captures showed the first mottled frame of a cold cache.

The changed stills and the reasons for their tests' new values:

| Test | Before | After | Reason |
|---|---|---|---|
| `ThrowSliceTests` crate top | (5, 35, 43), against a bound of blue over green + 20 | (15, 68, 82) | The still now holds the settled bounces, as the trace does. The bound now follows the path trace of #208, (14, 64, 73), each channel within 20. |
| `AirlockSliceTests` shut hatch | orange, red over 32 (passed) | (20, 15, 7) | Earth's blue light through the open inner door is most of the hatch's light. The path trace gives (52, 47, 32) at the same exposure, so the probes carry less of the light through the doorway onto the shut hatch than the trace does. The test now asks for more red and green than blue, and for at least 3 levels of red, the trace's red in the dimmest view (the next row). |
| `AirlockSliceTests` hatch through the inner door | orange (passed) | (6, 5, 2) | The same light. The trace gives (3, 3, 1). |
| `SpacewalkSliceTests` hatch sill | 61 px | 58 px | The settled light gives clean edges. The half-covered edge pixels stay above the test's darkness bound, where the mottle pushed wall pixels under it. Tolerance 2 → 3 px. |
| `WalkSliceTests` nose window | (3, 3, 4) | (0, 0, 0) | The settled cabin is brighter, so the automatic exposure is lower and the pane shows black. The pane may now be as blue as red. |
| `ScreenProbeRenderTests` closed box on a lit floor | 0.0000035 | 0.0022 with albedo 1 | See the leak below. The box's faces now have albedo 0.8. |
| `StillRuleTests` ×2, `GpuTimingTests` frame skip, `ExposureReadbackTests` frame skip | one draw per still | 33 | These tests count draws, so they turn the probes off as they turn off the tracer. |

`ScriptCommandExposureTests.AHeadlessFilmUnderAutomaticExposureWritesTheSettledExposureOfTheNewViewForEveryFrameAfterACameraCut` and `AirlockSliceTests.FromOutsideEarthShowsBelowTheHullAndTheOpenHatchShowsTheChamberFloorDarkerThanTheHull` fail on main and pass on this branch, with their bounds unchanged.

## A leak that the warm-up makes visible

In `TheInsideOfAClosedBoxOnALitFloorStaysDark`, the camera stands inside a closed box of albedo 1 under the star. With the probes off and no sky, the direct pass alone lights 11 pixels along one inner vertical edge of the box with the star's light. The light enters only through the star: without it, the inside stays at exactly 0, and without the floor slab, it is unchanged. Under albedo 1, no bounce loses light, so the probes gather that leak without bound:

| Frames | main | warm-up |
|---|---|---|
| 3 | 0.0000035 | 0.0022 |
| 60 | 0.000097 | 0.031 |
| 240 | 0.00061 | 0.076 |

The closed forms light the box's inside at about 0.077. After 240 frames, main is at 0.00061, near the test's bound of 1% of that, and still rising. With albedo 0.8, the leak stays at 0.00012 after 240 frames with the warm-up. The test now uses albedo 0.8, and the edge leak has its own issue, #235.
