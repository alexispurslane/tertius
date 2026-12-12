# Issue #279: the deck floor's reflection flickers in steps under the station's spin

After #277, nothing marked the deck's probes as the station turned. One region on the middle left of the deck's glossy floor still flickered, at about 2.2 times the spin-stopped view. This record gives the cause, the variants that were measured, the new rule for a long history that leaves the box, and the checks. All takes and timings ran on aleph (RX 9060 XT, RADV).

## The cause

The screen probes' temporal filter (THE BOX in `screen_probe_temporal.comp`) keeps two histories of each pixel's light: a long one of at most 48 frames (LongCap) and a short one of at most 4 frames (ShortCap). The box is the short history's level ± BoxWidth times the short history's noise. On main, when the long history's level left the box, the long history moved to the box's edge and dropped to ShortCap frames.

Under the spin, the Earth's reflection drifts slowly across the floor. A long history of 48 frames lags a drift by about 48 frames of its change. So wherever the drift's change was steep enough, it took the long history out of the box again each time the history had grown long enough to lag past the box's edge. Each exit dropped it to 4 frames, and it grew back by 1 frame per frame. The light followed in steps, a sawtooth, and the steps read as flicker.

A research copy wrote each pixel's exits from the box into a buffer. In the floor's quarter, 0.67% of the pixel-frames exited with the spin on and 0.12% with it stopped. The map of the exits matched the map of the flicker. A box that never cut the long history (BoxWidth 1000) flickered as the still view did in the render test below, at every rate from 0.1 to 2 times the deck's.

## The rule

The long history must follow a change of the light that the box sees, but a slow drift must not reset it. So the cut follows how far the long history left the box:

1. **The long history keeps its frames in a share.** The share is the box's half width over the long history's distance from the short history. The cut keeps at least as many frames as the short history holds, at most ShortCap. A jump of the light, far outside the box, cuts the long history to the short history's frames, as before. A drift that leaves the box by a little cuts it by a little.
2. **The long history blends this frame's light again at its new length.** It blends the rise-limited light, the one that the short history takes. A slow drift so settles at the length whose lag fits in the box, and the long history stays an average of many frames. On main, the long history at the box's edge carried the short history's noise. The rise limit keeps a sparkle, a ray that met a small bright light, out of the new blend. With the fresh light there, the still metal floor beside the lamps (`AStillFloorThatTheProbesLightBoilsLittle`) boiled at 0.125, against 0.018 with the rise-limited light.
3. **The box's half width is 4 short-history noise widths, up from 3.**

```glsl
    if (abs(apart) > half_)
    {
        l.frames = max(frames * half_ / abs(apart), min(frames, ShortCap));
        l.long_ = mix(last.long_, limited, 1.0 / l.frames);
    }
```

where

- `apart` = the long history's display level after this frame's normal blend, less the short history's.
- `half_` = the box's half width, in display levels.
- `frames` = the long history's frames after this frame's blend, at most LongCap.
- `l.frames` = the frames that the long history keeps.
- `last.long_` = the long history before this frame.
- `limited` = this frame's light, with its rise limited to RiseShare times the short history's level plus LeastRise.
- `l.long_` = the long history after this frame.

A first form also moved the long history to the box's edge where the rise limit had cut this frame's light. With the rise-limited blend, that step changed no pixel of any of the 16 probe history tests, so the rule leaves it out.

## The deck

The deck take is `scripts/temporal-upscale-timing.json` at 1920 × 1080 and exposure −0.04, 120 frames. The pictures show the lower left quarter of the frame, the floor, with main fafcc3939 on the left and the fix on the right.

![Frame 60, main left, fix right](pictures/deck-floor-frame60-main-left-fix-right.jpg)

![Frame 100, main left, fix right](pictures/deck-floor-frame100-main-left-fix-right.jpg)

The videos play at game speed, main on the left and the fix on the right:

- `videos/deck-floor-main-left-fix-right.mp4`: the floor's quarter at full size.
- `videos/deck-main-left-fix-right.mp4`: the whole deck at half size.

The measures are #277's, over the means of the quarter's 15 × 15 pixel blocks from frame 20, as a share of the floor's mean light. The flicker is the root mean square of each block's second difference from frame to frame, over √6, averaged over the blocks. A smooth change of the light drops out of it. The mottle is the mean change over 4 frames, and the light's true motion under the spin stays in it. The spin-stopped take is main with the station's attitude spin set to 0 in a research copy.

| Take | Flicker | Against spin stopped | Mottle |
|---|---:|---:|---:|
| spin stopped | 0.00033 | 1.00 | 0.0011 |
| main fafcc3939 | 0.00072 | 2.18 | 0.0033 |
| fix | 0.00037 | 1.12 | 0.0022 |

Flicker maps of the quarter, spin stopped at the top, main in the middle, the fix at the bottom, white at 4 times the spin-stopped mean:

![Flicker maps of the floor's quarter: spin stopped, main, fix](pictures/deck-floor-flicker-maps-still-main-fix.jpg)

Main's flicker gathers in the region on the middle left. On the fix's map no bright region remains, and a faint, even texture covers the lower floor. Two measures compare the region with the floor around it:

- The region and its ring: the region is the blocks where main's flicker, averaged over the 5 × 5 blocks around each, passes 3 times the spin-stopped take's mean: 576 blocks, block rows 5 to 35 and columns 0 to 40 of 36 × 64. The ring is the 597 blocks within 4 blocks of the region and outside it.
- The left half: block rows 4 to 33 and columns 0 to 31, against the rest of the quarter. It does not depend on main's map.

| Take | Region | Ring | Ratio | Left half | Rest | Ratio |
|---|---:|---:|---:|---:|---:|---:|
| spin stopped | 0.00038 | 0.00037 | 1.02 | 0.00038 | 0.00030 | 1.28 |
| main fafcc3939 | 0.00155 | 0.00060 | 2.58 | 0.00110 | 0.00044 | 2.50 |
| fix | 0.00051 | 0.00041 | 1.23 | 0.00045 | 0.00032 | 1.39 |

The fix takes away 89% of the region's excess flicker over its ring: 0.00095 on main, 0.00010 with the fix. It does not meet the issue's second criterion to the letter: the region still flickers 1.23 times its ring, where the spin-stopped take gives 1.02. Over the region, the fix flickers 1.34 times the spin-stopped take, and over the ring 1.11 times. The rest is the drift of the reflection that the long history must follow, which is fastest in the region. In the test's scene, a box that never cut the long history kept the flicker at the still view's (see "The test"). Such a long history would follow every change of the light only at the pace of its 48 frames.

## The test

`ProbeHistoryRenderTests` turns a glossy metal floor of roughness 0.38 and the eye past a glowing doorway about 200 m away, as #277's tests do. #277's tests keep two small lamps beside the doorway. Their sparkles raise each pixel's noise, which widens its box, and they raise the still view's flicker. So those tests passed on main. The new test, `AGlossyFloorUnderADistantLightWithoutSparklesThatTurnsAtHalfTheDecksRateStaysCalm`, turns the doorway alone, with no lamps, and bounds its flicker at 1.5 times the still view's (CalmShare).

| Rate, times the deck's | Still view | main | fix | box that never cuts |
|---:|---:|---:|---:|---:|
| 0.5 | 0.0008 | 0.0018 | 0.0010 | 0.0008 |
| 1 | 0.0008 | 0.0026 | 0.0013 | 0.0009 |
| 2 | 0.0008 | 0.0039 | 0.0019 | 0.0009 |

The test runs at half the deck's rate. The doorway's edge against the black is sharper than any shape that the deck's floor reflects, so the same turn changes the test's light faster than the deck's. At the deck's own rate, the fix leaves the test at 1.6 times the still view, while the deck itself is at 1.12 times. A long history that keeps its lag inside the box must shorten where the light changes fast. Only an estimate of the light's trend could carry such a drift at full length, and a trend that a research copy kept in 11 bits per pixel was too noisy to help.

The other 15 tests of the class pass on the fix. #277's tests with the lamps changed as follows:

| Test | main | fix | Bound |
|---|---:|---:|---:|
| Still view's flicker, with the lamps | 0.0384 | 0.0156 | none |
| Flicker at 2 times the deck's rate | 0.0295 | 0.0098 | 1.5 times still |
| Flicker at 2.5 times the deck's rate | 0.0316 | 0.0209 | 1.5 times still |
| Lag at 2 times the deck's rate | 0.0203 rad | 0.0354 rad | 0.04 rad |
| Lag at 10 times the deck's rate | 0.0163 rad | 0.0194 rad | 0.04 rad |
| Frames to follow the doorway going dark, metal floor | 16 | 18 | 24 |
| Still boil, metal floor of roughness 0.6 | 0.0273 | 0.0177 | 0.05 |

The wider box lets the long history lag more under a turn at 2 times the deck's rate, 0.035 rad against the bound of 0.04 rad, about a tenth of the reflection's lobe.

## The variants

Each variant ran in a research copy of main fafcc3939. "Test" is the flicker of the new test's scene at the deck's rate, against 0.0008 still and 0.0026 on main.

| Variant | Deck flicker | Test | Result |
|---|---:|---:|---|
| V1: frames cut in share, the long history still moved to the box's edge | 0.00048 | 0.0026 | the region still stands out |
| V8: V1 with a box of 4 | 0.00038 | 0.0022 | the long history still carries the short one's noise |
| Holt trend: the long history extrapolated by its trend, kept in 11 bits, three settings | 0.00061 to 0.00080 | | the trend's noise added flicker |
| N1: frames cut in share and the fresh light blended again, no move to the edge | | 0.0017 | sparkles entered: lamps' floors boiled at 0.125 |
| N2: N1, then moved to the edge if still outside | | 0.0026 | as main: the move to the edge pins it again |
| N4: N1 with the rise-limited light, moved to the edge only after a rise-limit cut | 0.00038 | 0.0017 | all other tests pass |
| N6: N4 with frames cut by the square root of the share | | 0.0015 | |
| N5: N4 with a box of 4 | 0.00037 | 0.0013 | all tests pass |
| N5 without the move to the edge, the fix | 0.00037 | 0.0013 | the same images in every probe history test |

N5 with the box's floor, LeastBoxShare, at 0.02 or 0.03 gave the same images as at 0.01 in the test: the probes' noise sets the box there, not the floor.

## Other scenes

| Check | main fafcc3939 | fix | Bar |
|---|---:|---:|---:|
| Orbit cabin ceiling's boil, #219's 7 windows at exposure −2.389354 | 0.502 | 0.454 | 0.50 |
| Boarding floor's grain at roughness 0.38 (`GlossyFloorRenderTests`) | 0.0070 | 0.0062 | |
| Boarding floor's mottle at roughness 0.38 | 0.0513 | 0.0368 | |

All 20 tests of `GlossyFloorRenderTests` pass on the fix. The reflection of a block that appears over the floor reaches 0.384 of its settled light in the second frame, against 0.413 on main, and its test's bound holds.

## Cost

The deck's time ran through `tools/ab-timing/ab_run.sh` with the exclusive GPU lock: `scripts/temporal-upscale-timing.json` at −0.04 stops, 1920 × 1080, 2/3 render scale, 5 interleaved runs per tree, at a load average of 8 to 14. The measure is #254's, the median over the runs of the GPU frame span without the capture pass.

| Tree | Median | Runs |
|---|---:|---|
| main fafcc3939 | 8.393 ms | 8.375, 8.393, 8.388, 8.415, 8.397 |
| fix | 8.394 ms | 8.419, 8.409, 8.394, 8.365, 8.374 |

The fix is 0.001 ms slower, within the noise of the runs. The timed fix, a58c00e57, still moved the long history to the box's edge after a rise-limit cut. The final form leaves those three lines out of the exit's path, with the same images. The temporal filter's pass, "screen probes", takes 0.290 ms in both. The report and both share tables are in `results/`.

## Mutants

Targeted mutants of the shader's rule ran against the 16 tests of `ProbeHistoryRenderTests` (before the move to the edge was left out, see "The rule"):

| Mutant | Result | Evidence |
|---|---|---|
| Move the long history to the box's edge at every exit after its new blend | killed | the new test and both tests at 2.5 times the deck's rate fail |
| Cut the long history to ShortCap frames at every exit, as main did, with the new blend | killed | the new test fails |
| No move to the edge | survives | the same images in all 16 tests: the rule now leaves it out |
| No new blend: only the frames fall | survives | the metal floor's still boil rises from 0.0177 to 0.0324, the 2.5 times test's flicker from 0.0209 to 0.0240, within their bounds |
| The new blend takes the fresh light, not the rise-limited one | survives | the metal floor's still boil rises to 0.0362, within its bound of 0.05. Without the move to the edge as well, it boils at 0.125 |
| The cut keeps at least 1 frame instead of the short history's frames (ShortCap before the review) | survives | within 0.001 of the fix in every test: a jump that cuts under ShortCap frames is rare in these scenes |
| A box of 3 | survives | the new test at 0.0012 against its bound of 0.0012, the deck at 1.15 times the spin-stopped view instead of 1.12 |

The surviving mutants change the boil or the flicker within the tests' bounds. The tests' bounds hold what the issues asked for, and the record keeps the measured margins instead of bounds tuned to this rule.
