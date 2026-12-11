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

## How to reproduce

- The tests: `dotnet test --project tests/Tertius.Rendering.Tests -c Checked --filter-class '*.ProbeLevelRenderTests'`. `TERTIUS_PROBE_FILTER_PASSES` sets the filter passes.
- The patch takes: the Release demo, headless, `--script docs/research/issue-242/scripts/orbitcabin.json --exposure -1.6 --in-flight 1 --bloom off` with `TERTIUS_PROBE_VIEW=1`, and `TERTIUS_PROBE_CACHE=0` for the cache off. Then `python3 scripts/patches.py -1.6 orbit <name>=<dir>/orbitcabin ...`.
- The trace: apply `scripts/dump.patch` to main, build the demo in Release, and run the same script with `TERTIUS_DUMP_VOLUME=<S>/pt8/dump/orbitcabin TERTIUS_DUMP_RAW_FRAMES=23 TERTIUS_DUMP_SCENE=1 --exposure 0 --in-flight 1`. Build `pt` in the dev shell with `g++ -O3 -ffast-math -fno-finite-math-only -std=c++20 -pthread -o <S>/pt8/pt scripts/pt.cpp`. Then `S=<S> TOOLS=<#208's tools> python3 scripts/ceil.py 2048`, where `<#208's tools>` is `docs/research/issue-208/tools` at dab9cdc3c (it holds `common.py`). A third argument sets `NOSUN=1`.
- The model: `python3 scripts/sim.py`.
