# Issues #296 and #276: the probes' packed light near black

Under the screen probes, a still rough sphere that reflects the stars swung by 3.2 % of the stars' mean M from frame to frame (#296). The cause is #276: the probes stored their reflection in a shared-exponent word in physical units, and that word is coarse near black. This record gives the diagnosis, the model that replaced the store, the tests, the films and the cost. All runs were on aleph (RX 9060 XT, RADV). The images repeat on one computer only.

## The diagnosis

The probes' temporal filter keeps each pixel's reflection in an RGB9E5 word (`shared_exponent.glsl`): 9 bits of mantissa per channel and one 5-bit exponent. The smallest exponent gives a fixed step of 2⁻²⁴, about 6 · 10⁻⁸, to every word whose largest channel lies below 2⁻¹⁵, about 3 · 10⁻⁵. The stars' reflection lies near 6 · 10⁻⁷, so it moves in steps of about 10 %. Four words held it: the integration's fresh reflection (`pixelLight.a`), the long history (`history.a`) and the two short histories in the counts record (`counts.z` and `counts.w`).

The test's snapshot keeps one clock time, so each frame is a headless still: the renderer resets its histories, draws 32 warm-up frames and then the shown frame. A history moves toward the fresh light by 1 / its frames. Once that share of the noise is less than half a step, the rounding holds the stored value. So each still's history froze at the step that its first noisy draws gave, and the center's light differed from one still to the next. Its lag-1 autocorrelation was 0.05, as independent stills give, and the same values came back exactly. In a running view of the same scene (the clock advanced by one film step per frame), main's rounding froze the history for good: the center read 0.971 of M on all 96 frames. #304 reads 0.932 of M there, with a standard deviation of 0.0017 of M and a lowest frame at 0.995 of the mean. The test keeps the stills, because the running view does not fail on main.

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

## The top of the window

A shared-exponent word holds at most `SharedExponentMax`, 65408. Pre-exposed, that top lies at 65408 in display units, 16 stops over a display level of 1, and it moves with the exposure in physical units: at 10 stops, the most that `AutoExposure.Default` allows, it lies at 64. On main it lay at 65408 in physical units at every exposure. The check counted the packed words at the top, on main 1b6a83776 and on #304 31a38a4ae, in research copies (`scripts/`). `counter.py` adds a readback that counts, after each frame, the words with a channel at 65408 in four kinds: the fresh reflection (`pixelLight.a`), the history's reflection (`history.a`) and the two short histories (`counts.z` and `counts.w`). `host.py` calls it after each shown frame of a demo script, and `R304.cs` from the tests. All runs used the scene's own auto exposure.

| Place | Frames | Exposure, stops | Brightest pixel, display units | Words at the top, main | Words at the top, #304 |
|---|---:|---|---:|---:|---:|
| Doorway walk with its lamps, roughness 0.1, 0.2 and 0.38, walk and 256 still frames | 1071 | −1.43 to 0.53 | | 0 | 0 |
| Orbit cabin, 16 times over one orbit, 36 views each (`mk_orbit2.py`) | 11520 | −4.91 to 3.38 | 1225 | 0 | 0 |
| Stars test, stills and running view | 192 | 17 | | 0 | 0 |

The sun stands in the cabin's end window at the 12th of the 16 times (`pictures/orbit-sun-in-view-304.png`). There the brightest pixel reads 2.0 · 10⁴ in physical units at −4.05 stops, 1225 in display units, 5.7 stops under the top. In the umbra the exposure rises to 3.4 stops, and the brightest pixel reads 2.0 in physical units. A positive control ran the doorway walk at a fixed 16 stops: #304 put up to 15216 fresh words and 6030 history words at the top in a frame, and main none. So the counter sees the clip, and at the scenes' own exposures nothing clips. The stored unit keeps no shift.

The lamps' 10 % halo in the doorway walk (`halo.py`), as #281 and #290 measure it: per lamp, the floor pixels of its window above 10 % of the window's peak. The light is the HDR luminance in physical units, the mean of still frames 4 to 255. The exposure was the same on both to 0.01 stop.

| Roughness | Lamp | Main, pixels | Main, light | #304, light in main's halo | Change |
|---|---|---:|---:|---:|---:|
| 0.10 | left | 103 | 2562.74 | 2562.73 | −0.00 % |
| 0.10 | right | 101 | 2521.02 | 2521.03 | +0.00 % |
| 0.20 | left | 135 | 1348.80 | 1354.11 | +0.39 % |
| 0.20 | right | 134 | 1316.87 | 1316.49 | −0.03 % |
| 0.38 | left | 1489 | 686.29 | 667.45 | −2.75 % |
| 0.38 | right | 3052 | 854.69 | 859.99 | +0.62 % |

At 0.1 the halo is the rays' alone, so the two match. At 0.38 the halo holds the probes' reflection, and the two lamps move by −2.75 % and +0.62 %. Their sum moves by −0.9 %. No word reached the top in these runs, so no lamp loses light to a clip. The change comes from the probes' noise, whose draws part between the two codes once their stored values differ. `results/clip-check.txt` holds every count, the control, the sweep per time and the walked frame's halo.

## The suites

On 7bdbc36f4 the whole Rendering suite passed in Checked, 4156 tests with 4145 passed and 11 skipped, and in Release, 4155 tests with 4144 passed and 11 skipped.
