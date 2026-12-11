# The level of the screen probes' light (#242)

Issue #242 says that the screen probes light the orbit cabin's ceiling 17% brighter than the path trace: main 1.092, uniform rays 1.039, the trace 0.930. This record finds where the probes' level differs from an exact answer, and why.

## Terms

- **Probe level**: the mean indirect diffuse light that the probes give a patch of pixels, as E / π in W/(m² sr), with E the irradiance. A white surface shows E / π.
- **Cell**: one of the 64 squares of a probe's 8 × 8 equal-area octahedral map. Each covers 4π / 64 sr. Each frame, a probe traces one ray per cell, at the probe's jitter point inside the cell (`cellJitter`).
- **Steering**: main's share of a probe's 64 rays (`shareRays` in `screen_probe_trace.comp`). Up to 12 cells of the most light each get 4 rays, one per quarter, and the cell keeps their mean (a split cell). Each pays with a 2 × 2 block of the least light, which gets one ray for its 4 cells (a merged block).
- **Uniform rays**: steering off, one ray per cell.
- **Exact cosine**: a diagnostic in place of the harmonics. The probe sums each cell's light times the cosine to the probe's own normal, so a flat surface gets the irradiance of the rays with no band limit.
- **L2 band limit**: the probes keep their light as spherical harmonics of bands 0 to 2. The irradiance from them weighs a direction at angle θ from the normal by K(μ) = 1/4 + μ/2 + (5/16)(3μ² − 1)/2, with μ = cos θ, in place of max(μ, 0). K is 8% low at μ = 0.5 and above max(μ, 0) for μ < 0.25.

## A scene with an exact answer

`ProbeLevelRenderTests` builds a closed white room, 4 m × 2.5 m × 4 m, with one opening of 0.8 m × 0.5 m in a wall 10 cm thick. A glowing floor outside, below the opening, sends its light up through it onto the ceiling. The cache is off, so the ceiling's light is the glow through the opening, which the test integrates exactly. The camera looks straight up at the ceiling, and the test reads a 16 × 16 pixel patch over 160 frames.

The whole opening lies inside one cell of the probes over the patch, and covers 21% of it. That is the case where the place of the light inside a cell matters most.

| Variant | Filter passes | Ceiling / exact |
|---|---|---|
| main (steering, R2 jitter) | 2 | 0.813 |
| main | 0 | 0.985 |
| uniform rays | 2 | 0.935 |
| uniform rays | 0 | 0.929 |
| steering, white-noise jitter | 2 | 0.815 |
| steering, white-noise jitter | 0 | 0.880 |
| uniform rays, exact cosine | 2 | 1.002 |
| uniform rays, exact cosine | 0 | 0.992 |
| steering, white-noise jitter, exact cosine | 2 | 0.873 |

A CPU model of the same probe (`scripts/sim.py`) gives 0.935 for one ray per cell projected at its own direction, which is the L2 band limit alone. It gives 0.843 when each cell's mean light is projected at a random point of the cell.

Findings:

1. Uniform rays give the exact level. With the exact cosine they read 0.992 and 1.002. With the harmonics they read 0.93, the L2 band limit's value for this scene.
2. Steering changes the level, by −19% to −6% here. Two faults cause it:
   - A split cell's light is the mean of its 4 quarter rays, but the harmonics project it at the cell's one jitter point. So the light moves from where its rays found it to a random point of the cell. In the model, that alone takes this scene from 0.935 to 0.843.
   - The choice of the cells to split reads the last frame's light, which the same R2 sequence of jitter points gathered. Each frame's point follows from the last one, so the choice and this frame's rays are not independent. With white-noise jitter, steering at 0 filter passes moves from 0.985 to 0.880.
3. Merged blocks hold no light in this scene, so it does not test them. A merged block puts its one ray's light into all 4 cells, which moves light in the same way as a split cell.

## The orbit cabin

The patch takes of #219 (`scripts/orbitcabin.json`, `TERTIUS_PROBE_VIEW=1`, `--exposure -1.6 --in-flight 1 --bloom off`), means of stills 8 to 23:

| Variant | Ceiling | ± over the stills |
|---|---|---|
| main | 1.092 | 0.029 |
| uniform rays | 1.091 | 0.025 |
| uniform rays, exact cosine | 1.109 | 0.025 |
| main, exact cosine | 1.109 | 0.029 |
| main, cache off | 0.397 | 0.003 |
| uniform rays, exact cosine, cache off | 0.413 | 0.010 |

Here steering and uniform rays give the same level, and the L2 band limit takes 1.6%. The "uniform rays 1.039" of the issue came from #219's aim experiment, whose uniform rays put each 2 × 2 block's mean light into its 4 cells. That moves light inside a block, as a merged block does, so it is not a plain uniform estimate.

### The trace's 0.930 belongs to an older scene

The trace's 0.930 is #227's number, from #208's dump of the orbit cabin. The scene has changed since. A new dump of main 3a6eeca63 (`scripts/dump.patch`, frame 23 of the same script) and the same tracer (`scripts/pt.cpp`, mode `irr`, 2,048 paths per point, every 12th pixel of the patch, `scripts/ceil.py`) give:

| Light on the ceiling patch | Trace now | Engine (main) |
|---|---|---|
| Every bounce | 1.171 ± 0.013 | 1.092 |
| First bounce only | 0.531 | 0.397 (cache off) |
| Later bounces | 0.640 | 0.695 (cache's share) |
| Without the sun | 0.017 | |

So on today's scene, main reads 7% under the trace, not 17% over it. Almost all of the ceiling's light comes from the sun. The engine's first bounce is 25% under the trace's, and its later bounces are 9% over.

## The fix

The faults have one cause: light moved away from the direction where its ray found it, or a ray counted by a weight that depended on its light. The fix keeps each ray's light at its own direction, and gives every weight from the place of the probes alone.

1. **The cell's point.** A cell keeps one light and one point, the place of one of its rays (`cellPoint` in `screen_probe.glsl`). A split cell keeps its 4 quarters' mean at one quarter's ray, chosen with a chance equal to that ray's share of the 4 rays' light. Then the light times the chosen direction's harmonics is, on average, the mean of each ray's light times its own direction's harmonics. A merged block puts 4 times its ray's light into the cell where the ray ends, at the ray's place, and none into the other 3.
2. **Independent places.** The rays' places inside their cells come from a hash of the probe and the frame (`cellJitter`). The R2 sequence over the frames set each place from the last one, so the cells that steering chose depended on where this frame's rays landed.
3. **The harmonics gather the rays.** Each probe projects its own rays and those of the probes of the 5 × 5 tiles around it, each at its own direction, weighted by the Gaussian of the neighbor's distance from the probe's tangent plane and a tent of 1, 2, 3, 2, 1 over the tiles (`screen_probe_harmonics.comp`). The spatial filter still runs, but only for the light that steers the next frame's rays.

Two forms of step 3 failed, and they show why no weight may depend on a ray's hit:

| Harmonics' form | Steered / exact | Uniform / exact |
|---|---|---|
| Filter's averaged cells, at this probe's points (main's form, with the cells' points) | 0.931 | 0.999 |
| Filter's hit test, each ray at its hit as seen from this probe | 0.927 | 1.108 |
| Filter's hit test with last frame's distance | 0.929 | 1.113 |
| No hit test, each ray at its hit as seen from this probe | 0.982 | 0.982 |
| No hit test, each ray at its own direction (chosen) | 0.986 | 0.987 |

Here "exact" is the exact light under the L2 band limit. The filter's hit test takes a neighbor's ray of the same cell only where its hit, seen from this probe, stays inside the cell. A near hit moves more by parallax than a far one, so the test drops near walls more often than a far opening, and the far light weighs more. The rays of other cells that would move into the cell never count. Main's form happened to give uniform rays the right level in this scene, and steered rays 7% less. The form that reprojects each ray to its hit failed 6 open-floor tests by 13%: a neighbor's ray that hits the floor 1 cm away lies on this probe's horizon, where the band-limited cosine still weighs 0.094.

Without the hit test, a neighbor that saw past a near blocker can lighten this probe's contact shadow. The weight of the tangent plane still keeps out probes on other surfaces. The screen probe tests, which include a thin wall between a lit and a dark room, pass. The deck's gray box keeps its darkening at the base (`pictures/deck-gray-box.jpg`, main left, this branch right).

## Results

| Measure | main | This branch | Bar |
|---|---|---|---|
| Opening, steered / band-limited exact | 0.870 | 0.986 | 1 ± 0.03 |
| Opening, steered / uniform | 0.870 | 0.999 | 1 ± 0.02 |
| Orbit ceiling, steered | 1.092 ± 0.029 | 1.153 ± 0.033 | trace 1.171 ± 0.013, ± 3% |
| Orbit ceiling, uniform | 1.091 ± 0.025 | 1.142 ± 0.031 | the steered level within noise |
| Orbit ceiling, cache off | 0.397 | 0.431 | trace's first bounce 0.531 |
| Orbit ceiling, change between frames (YDIF) | 0.583 | 0.579 | |
| Orbit ceiling, slow boil, local | 1.265 | 1.360 | |
| Orbit ceiling, slow boil, detrended | 1.544 | 1.860 | |

The orbit ceiling now reads 1.5% under the trace. The ceiling's slow boil rises by 7% (local), and the change between frames stays. The boil comes from the independent places: with the R2 places, this branch's boil is 1.245. But R2 brings the bias back where steering follows a probe's own rays: with 0 filter passes, steered rays read 1.10 of uniform. A sequence that spreads the places over the frames, without one place that follows from the last, could give both. Guiding (#243) changes how the rays choose their directions, so it is the place for that.

The probes' first bounce on the ceiling (cache off) is still 19% under the trace's. The later bounces, which the cache carries, make up for it. This branch does not find why.

`videos/orbit-ceiling.mp4`: the orbit cabin at game speed, 3.5 s, main on the left and this branch on the right, both at −2.389 stops (`scripts/rect-lamps-warm.json`).

### What the tests prove

The issue asks for a test that proves two things: the orbit ceiling within 3% of the trace, and steered and uniform rays at one level. A test cannot run the trace, so the room with one opening stands in for the orbit cabin. It has the same fault (a small bright opening that lights a ceiling and that steering splits), and its exact answer is a sum over the opening. The tests compare the probes with that sum up to the harmonics' band limit, so they hold the probes to the light itself and not to a trace's noise. The orbit ceiling's number against the trace (1.153 against 1.171) is a measurement of this branch, not a test.

| Test | What it proves |
|---|---|
| `UnderAnOpeningTheCeilingTakesTheGlowThatTheOpeningShowsUpToTheHarmonicsBandLimit` | steered rays read the exact level within 3% |
| `UnderAnOpeningSteeredRaysGiveTheCeilingTheLevelOfUniformRays` | steered and uniform rays read one level within 2% |
| `AnOpenFloorUnderAnEvenSkyTakesPiTimesTheSkysRadiance`, steering on and off | an open floor takes π L with each |
| `TheHarmonicsBandLimitTakesAboutSevenPercentOfTheCeilingsLightUnderTheOpening` | the band limit's 7%, so a change of the harmonics must change the first test |
| `TheNeighborsRaysQuietTheFlickerOfTheCeilingUnderTheOpening` | the harmonics' gather of the neighbors' rays: the patch's light changes by 2.9% between frames with it and 12.8% without |

### Mutation testing

`tools/mutate.py` ran 15 mutants of the changed shader lines against `ProbeLevelRenderTests` and `ScreenProbeRenderTests`. The tests killed 8: fixed places over the frames, the quarters' axes swapped, always quarter 0, a block's light not 4 times, the neighbors at this probe's points, the steering switch ignored, a split cell's point at the jitter, and (after the flicker test) no gather. The survivors:

| Mutant | Why no test kills it |
|---|---|
| A split cell keeps quarter 0's hit distance | Only the spatial filter's hit test reads the distance, and the filter only steers the next frame's rays. Where the rays go changes the noise and not the mean, which the steered-against-uniform tests hold. |
| A merged block's light in its first cell, and its point at the ray's jitter in 2 forms | A block merges only while one cell outweighs the whole block (`screen_probe_trace.comp`, THE RAYS' SHARE), so its light is less than one split cell's. These mutants move that light by at most one cell, about 22°, inside the block. In the room with its floor and walls glowing at 4 different levels, they moved the ceiling by 0.03% or less (steered against uniform: 1.0003, then 1.0004 to 1.0006). The factor of 4 itself matters, and `InsideAGlowingClosedBoxEverySurfaceTakesTheGlowOfAllBouncesAsItsDiffuseLight` kills its mutant. |
| The gather without the tent, without the plane weight, or with an own weight of 1 | These weights set how far and across which surfaces the gather blurs the light. On the flat ceilings and floors of the tests every neighbor sees the same light, so they change no level. A test of the plane weight needs probes of two surfaces at different light in one gather, with a known answer. |

### Cost

`tools/ab-timing/ab_run.sh` on aleph, the gray-box deck (`scripts/temporal-upscale-timing.json`) at 1920 × 1080 and 2/3 scale with `--step-timestamps on`, 5 interleaved runs of main (3a6eeca63) and this branch (074be8b8a):

| Step | main, ms | This branch, ms |
|---|---|---|
| Frame, median | 5.177 | 5.269 |
| Screen probes: harmonics | 0.014 | 0.086 |
| Screen probes: filter | 0.060 | 0.069 |
| Screen probes: rays | 0.711 | 0.717 |

The frame costs 0.092 ms (1.8%) more, and every run differs. The harmonics now read the cells of 25 probes per probe. The frame stays far inside the budget of 8.6 ms.

## How to reproduce

- The tests: `dotnet test --project tests/Tertius.Rendering.Tests -c Checked --filter-class '*.ProbeLevelRenderTests'`. `TERTIUS_PROBE_FILTER_PASSES` sets the filter passes.
- The patch takes: the Release demo, headless, `--script docs/research/issue-242/scripts/orbitcabin.json --exposure -1.6 --in-flight 1 --bloom off` with `TERTIUS_PROBE_VIEW=1`, and `TERTIUS_PROBE_CACHE=0` for the cache off. Then `python3 scripts/patches.py -1.6 orbit <name>=<dir>/orbitcabin ...`.
- The trace: apply `scripts/dump.patch` to main, build the demo in Release, and run the same script with `TERTIUS_DUMP_VOLUME=<S>/pt8/dump/orbitcabin TERTIUS_DUMP_RAW_FRAMES=23 TERTIUS_DUMP_SCENE=1 --exposure 0 --in-flight 1`. Build `pt` in the dev shell with `g++ -O3 -ffast-math -fno-finite-math-only -std=c++20 -pthread -o <S>/pt8/pt scripts/pt.cpp`. Then `S=<S> TOOLS=<#208's tools> python3 scripts/ceil.py 2048`, where `<#208's tools>` is `docs/research/issue-208/tools` at dab9cdc3c (it holds `common.py`). A third argument sets `NOSUN=1`.
- The model: `python3 scripts/sim.py`.
- The steering switch: `TERTIUS_PROBE_STEERING=0`, or `VulkanRenderer.ScreenProbeSteering` in a test.
- The stillness: the take `--script scripts/rect-lamps-warm.json --exposure -2.389354 --video <dir>/w.mkv --fps 60`, then `ffmpeg -i w.mkv -vf "crop=1200:300:360:0,signalstats,metadata=print:key=lavfi.signalstats.YDIF:file=-" -f null -`, mean from frame 30, and `python3 scripts/boil.py w.mkv 1200:300:360:0`.
- The video: the two takes' `w.mkv` from 0.5 s, each scaled to 960 px wide, with `hstack`, `libx264 -crf 18`.
- The deck: `--script scripts/cnt-deck.json --size 1920x1080 --gray-box --exposure -0.04 --video <dir>/deck.mkv --fps 60`, frame 119.
