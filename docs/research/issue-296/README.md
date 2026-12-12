# Issues #296 and #276: the probes' packed light near black

Under the screen probes, a still rough sphere that reflects the stars swung by 3.2 % of the stars' mean M from frame to frame (#296). The cause is #276: the probes stored their reflection in a shared-exponent word in physical units, and that word is coarse near black. This record gives the diagnosis, the model that replaced the store, the tests, the films and the cost. All runs were on aleph (RX 9060 XT, RADV). The images repeat on one computer only.

## The diagnosis

The probes' temporal filter keeps each pixel's reflection in an RGB9E5 word (`shared_exponent.glsl`): 9 bits of mantissa per channel and one 5-bit exponent. The smallest exponent is 2⁻¹⁶. Below about 1.5 · 10⁻⁵ the word's step is a fixed 3 · 10⁻⁸. The stars' reflection lies near 6 · 10⁻⁷, so it moves in steps of about 5 %. Four words held it: the integration's fresh reflection (`pixelLight.a`), the long history (`history.a`) and the two short histories in the counts record (`counts.z` and `counts.w`).

The long history moves toward the fresh light by 1/48 of their difference per frame. That is less than half a step, so the stored value rests until one noisy frame rounds it a whole step. The guided rays' noise so turns it into a random walk in 5 % steps. The center's light was white from frame to frame: its lag-1 autocorrelation was 0.05, and the same values came back exactly.

The scratch test filmed the center's 21 × 21 pixels for 96 frames. The table gives the standard deviation over frames 17 to 96 as a share of M. Each row changed one thing on main 1b6a83776.

| Variant | Standard deviation, share of M | Mean, share of M | Lowest frame, share of M |
|---|---:|---:|---:|
| main | 0.0322 | 0.954 | 0.872 |
| Guiding off | 0.0000 | 0.941 | 0.941 |
| No box cut | same as main | | |
| The long history's fall limited | same as main | | |
| Follow weight 0 | same as main | | |
| Hardware reflection rays off | same as main | | |
| Steering off | 0.0308 | | |
| 10 stops over the physical exposure, not 7 | 0.0277 | | |
| 4 stops over the physical exposure | 0.0423 | | |
| Spatial filter off | 0.0442 | | |
| Fresh light only, no history | 0.0476 | 0.932 | |
| Packed values scaled by 2¹⁶ before the pack | 0.0074 | 0.927 | 0.908 |

Guiding off gives a still image because the unguided rays repeat each frame. The scale by 2¹⁶ is the diagnostic form of #276's design. It cut the swing by 4.3 times.

## The model

Every probe light record that outlives its pass holds the light times the exposure scale, 2^stops, of the frame that wrote it: the integration's light of the frame, the long histories and the short histories. That puts the stored light near display level in every scene, where the shared exponent's steps are 0.2 % to 0.4 %. THE STORED UNIT in `screen_probe.glsl` gives the rule.

- The integration multiplies its diffuse light and its reflection by this frame's scale before it stores them (`storedLight`).
- The temporal filter reads the last frame's records, which hold the last frame's scale. It multiplies them by 2^(`exposureStops` − `historyStops`) (`carriedLight`), as the accumulation does. `historyStops` holds the exposure that the last frame's passes used: the late adapt step writes it on an ordinary frame, and the early cut step on a cut. Under a fixed exposure all three floats hold the seed.
- The display level that the filter's box uses is now the record's own luminance. It took the luminance times the scale before.
- `screenProbeLightAt` divides by this frame's scale, so the composite, the screen tracer and the accumulation still read physical units.
- The cells, the harmonics and the hash grid cache keep full floats in physical units. A full float keeps its relative precision down to about 10⁻³⁸, so they need no change. The cache did not round in the exposure step test.

The near-black floor test found one more term that depends on the light's size. The trace floors a probe's mean importance before it adds the floor of the cosine to every cell (THE RAYS' SHARE in `screen_probe_trace.comp`). The least mean was 10⁻⁶ in physical units. Under a sky of 2⁻²⁰ the mean is about 2.4 · 10⁻⁷, so the least mean raised every cell's floor about 4 times. The probe then gave fewer rays to its bright cells than the same probe under a sky of 1. The least mean is now 10⁻³⁰. It only keeps a probe that found no light from a mean of 0.

## The tests

| Test | main 1b6a83776 | #296 | Bound |
|---|---|---|---|
| `UnderTheProbesTheStarsReflectionHoldsStillFromFrameToFrame`: standard deviation over frames 17 to 96, share of M | 0.0322 | 0.0072 | 0.01 |
| The same test: lowest frame, share of the frames' mean | 0.914 | 0.981 | at least 0.97 |
| The same test: mean, share of M | 0.954 | 0.926 | 0.9 to 1.1 |
| `AFloorLitNearBlackShowsTheProbesLightOfTheSameFloorLitAtDisplayLevel`, metal floor of roughness 0.5: worst pixel's difference | 0.206 | 0.00000 | 0.01 |
| The same test, median pixel | 0.019 | 0.00000 | |
| The same test, matte floor: worst pixel | 0.0026 | 0.00000 | 0.01 |
| `TheProbesLightHoldsInPhysicalUnitsWhenTheExposureStepsInAStillView`: largest change in the 8 frames after the step, share of the light before it | 0.0022 | 0.0022 | 0.02 |

The near-black floor test renders a white floor under a uniform sky of 1 at 0 stops and under a sky of 2⁻²⁰ at 20 stops, and divides the second by 2⁻²⁰. The HDR image holds full floats in scene units, and a power of two scales a full float exactly. So the two frames differ only where a store or a constant treats near-black light otherwise than bright light. The matte floor passed on main, because its long history keeps full floats. With the pre-exposure alone, the metal floor still differed by 3.7 % at its worst pixel. The least mean importance above was the cause. With both changes, the two frames match to 5 decimals at every pixel.

The exposure step test lets a panel glow 64 times brighter after 64 frames. The panel faces the eye from above the floor, and a black box behind it keeps its light off the floor that the test reads. The auto exposure has no time constants, so it falls by about 3.7 stops in one frame. The test passes on main, which stored physical units. Against a variant of #296 that drops the ratio, the floor read 12 to 27 times its light after the step.

On main the lowest frame of the swing test was 0.872 of M, 0.914 of the frames' mean. The pre-exposure lowered the stars' mean from 0.954 to 0.926 of M. The diagnostic scale by 2¹⁶ gave 0.927 too. So the rounding walk lifted main's mean, and #296 shows the mean that the probes' rays find.

## The films

The films are those of #292's record: the deck (`scripts/temporal-upscale-timing.json`, 1920 × 1080), the boarding (`docs/research/issue-237/boarding.json`) and #243's orbit ceiling (`docs/research/issue-243/scripts/rect-lamps-long.json`). [film_lg.py](../issue-292/film_lg.py) measures grain, step and #279's flicker in 8-bit luma levels, and #243's `boil_windows.py` the ceiling's boil over 7 windows. Main is 1b6a83776. The raw output is in [results/films.txt](results/films.txt).

| Film | Measure | main | #296 |
|---|---|---:|---:|
| Deck floor, lower left quarter | grain / flicker | 0.618 / 0.0255 | 0.619 / 0.0255 |
| Deck, whole frame | mean difference from main per pixel and frame | | 0.045 levels, 99th percentile 1 level |
| Boarding floor, rows 0.6 to 1 | grain / flicker (standard error of flicker 0.033) | 0.697 / 2.497 | 0.697 / 2.509 |
| Orbit ceiling | boil (standard error 0.007 on both) | 0.455 | 0.452 |

Every change lies within its standard error. The deck's lights lie far above the shared exponent's coarse range, so its frames differ from main's by less than one 8-bit level at 99 % of the pixels.

- Deck, frame 100: [pictures/deck-frame100-main-left-fix-right.png](pictures/deck-frame100-main-left-fix-right.png)
- Boarding, frame 120: [pictures/boarding-frame120-main-left-fix-right.png](pictures/boarding-frame120-main-left-fix-right.png)
- Boarding film, main on the left: [videos/boarding-main-left-fix-right.mp4](videos/boarding-main-left-fix-right.mp4)

## The cost

`tools/ab-timing/ab_run.sh` timed the deck (`scripts/temporal-upscale-timing.json`, 1920 × 1080 output at 2/3 render scale) 8 times per tree, interleaved, on aleph, with #296's head 7bdbc36f4 against main 1b6a83776. The memory clock stayed at 1258 MHz in every run. The raw report is in [results/ab-deck.txt](results/ab-deck.txt).

| Measure, ms (median of 8) | main | #296 |
|---|---:|---:|
| GPU frame span without the capture pass | 8.583 | 8.566 |
| Probes' temporal filter | 0.285 | 0.285 |
| Probe integration | 0.610 | 0.609 |
| Composite | 0.191 | 0.172 |

The frame span differs by −0.017 ms, and the runs of the two trees overlap, so the change costs nothing that the A/B can see. The new work is a few multiplies per pixel. A first A/B of 6 runs, while other work loaded aleph, gave two of main's runs at 11.7 ms and was set aside.

## The suites

On 7bdbc36f4 the whole Rendering suite passed in Checked, 4156 tests with 4145 passed and 11 skipped, and in Release, 4155 tests with 4144 passed and 11 skipped.
