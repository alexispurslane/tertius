# Issue #289: the probes borrow the reflection rays

Issue #289 asks whether the screen probes gain when they also take the reflection rays of the screen tracer, by the
rule of #284. This record holds the situation check, written before any build, and then the measurements.

## Terms

- A cell is one square of a probe's 8 × 8 equal-area octahedral map (`screen_probe.glsl`). It covers 4π / 64 =
  0.196 sr, a square of about 25° on a side (CellAngle, 0.443 rad). The map lies in the frame's axes, so about 32
  cells lie above a probe's surface.
- A cell's light is the sum of its rays' light over the density of all the probe's rays at each ray's direction,
  over the cell's solid angle (`screen_probe_trace.comp`). The harmonics need that unbiased sum (#242).
- A block ray is the reflection ray of one 2 × 2 pixel block, from one chosen pixel of the block
  (`screen_trace_block_rays.glsl`). Its record holds its light, its hit distance, its direction and the density
  with which its pixel drew it. A probe's tile of 16 × 16 pixels holds 64 blocks.
- The core of a reflection lobe is the half vectors within 7.2° of the normal (#281, `reflection_core.glsl`). The
  rays draw only from the core. In directions, the core is a cone of about 14.4° around the mirror direction at
  normal view, 0.197 sr, about one cell.
- A borrowed ray is a block ray of the probe's tile that the probe counts as one of its own rays, by the balance
  heuristic over the probe's own density and the senders' densities (#284's rule).
- The share of cells reached is, for one probe, the number of its cells above its surface where at least one
  borrowed ray ends, over the number of its cells above its surface.

## The situation check

### What the probes would gain

1. Few cells. All the block rays of a flat tile leave in about one direction. Across a tile of 16 pixels the view
   turns by less than 1°, so the mirror directions of the 64 blocks lie within one core of each other. Their core
   cones of 14.4° then fall into 1 to 4 cells. At roughness 0.25 and below, the GGX draws inside the core gather
   within about 7° of the mirror direction (α = 0.0625), so most of them fall into 1 or 2 cells. Only a curved
   surface or a normal map spreads them wider. So the borrowed rays reach about 1 to 4 of the 32 cells above the
   surface, 3% to 13%, on a surface where every pixel traces.
2. Few surfaces. A pixel traces a reflection ray only under roughness 0.5 (`ScreenTrace.MaxRoughness`). A matte
   surface lends no rays, so its probes gain nothing.
3. A small share of the noise. A probe's irradiance weighs each cell by the cosine to its normal. If the cells'
   errors are independent and alike, a cell holds cos² θ / Σ cos² of the irradiance's variance, and Σ cos² over the
   32 cells above the surface is about 32 / 3 ≈ 10.7. The mirror direction of a floor seen at a depression of δ
   lies at cos θ = sin δ from the normal. At δ = 30° that cell holds 0.25 / 10.7 = 2.3% of the variance, and at
   δ = 60° it holds 7%. So even a cell without any noise lowers the probe's standard deviation by only about 1% to
   3.5%. The gain is larger only where the mirror cell holds a bright, noisy source. Steering (#223) already gives
   up to 4 rays to the cells of the most light.
4. Part of a cell only. The borrowed rays sample the core around the mirror direction. A cell is a square of 25°, and
   at roughness 0.25 the draws cover a disk of about 7° radius in it, about a quarter of the cell. The balance
   heuristic lowers the variance only where the borrowed density is high, so the rest of the cell keeps its own
   ray's noise.
5. Shared noise of the cache. On the orbit ceiling, 63% of the light comes through the hash grid cache (#227, #242).
   A borrowed ray that ends on the same surface reads the same cache cells as the probe's own ray, so it does not
   average out the cache's own noise.
6. Last frame's rays. The probe pass runs before the tracer, because the tracer's leaving light reads this frame's
   probe light (`VulkanRenderer.RegisterPasses`). So a probe can take only the last frame's block rays. Their
   senders must be reprojected to this frame. The rays are new samples that the probes' history does not hold, so
   this lowers the gain only by the reprojection's losses.

So the probes would gain fewer noisy probes only on glossy surfaces, and there by at most a few percent of the
standard deviation. They would gain fewer rays only if the borrowed rays covered whole cells.

### What the borrowed rays cost

1. Reads. Each probe reads its tile's 64 block records, 24 bytes each, about 1.5 KB. At 2/3 scale on the deck
   there are about 3,600 probes, so about 5.4 MB per frame. The balance heuristic also needs each sender's lobe:
   its normal, roughness and view, read from the G-buffer at 64 pixels per probe.
2. Arithmetic. For each own ray in a reached cell, the balance heuristic sums the density of each of the 64 senders
   at that ray's direction (`reflectionDensity`). For each borrowed ray, it needs the probe's own density at the
   ray's direction (the plan's and the guide's, as in `screen_probe_trace.comp`).
3. Registers and shared memory. The cell sums of `screen_probe_trace.comp` read the rays of other invocations from
   shared memory. The borrowed rays need the same, about 2 KB more per probe. #298 measured that 768 bytes more of
   shared memory made the probe rays 0.22 ms slower on the deck, likely because fewer probes then fit on each
   compute unit.
4. A pass. None is needed: the reads fit into the probe rays' pass. A binding of the tracer's block images to the
   probe pass is needed.

### What skipped probe rays could save

A probe's 64 rays run as one workgroup of 64 invocations, one or two waves. A wave ends when its slowest ray ends. A
probe that skips the rays of 1 to 4 cells leaves its waves running, so it saves about nothing. Even at a saving in
proportion to the rays, 4 of 64 rays are 6% of the rays' 2.165 ms on the deck (#254), 0.14 ms. A skipped cell also
holds only the borrowed rays' core, so the rest of the cell loses its light unless the borrowed rays cover it whole.

### Expected verdict

A likely negative: a gain of a few percent of the grain on glossy surfaces only, no gain on matte ones such as a
ceiling, and a cost of reads, density sums and shared memory on every probe. The deck is at about 8.72 ms, over the
8.6 ms bar under a one-time exception, so any cost needs an equal saving, and the skipped rays give about none.

## How the measurements bound the answer

The experiment measures both sides with bounds, so that a full build of the balance heuristic is needed only if
the bounds leave the answer open.

| Measurement | Variant | What it bounds |
|---|---|---|
| Share of cells reached | the last frame's block records of each probe's tile, mapped to the probe's cells | the reach of the borrowing, exact |
| Grain, boil and level | each reached cell traces 8 more own rays of the probe's own density | the most that borrowing could lower the noise: more rays over the whole cell, of this frame, with an exact density |
| Cost of the borrowing | the reads of the 64 records and the pooled balance heuristic, with the result kept | the cost of one real form of the borrowing |
| Saving of skipped rays | each reached cell skips its own ray | the most that skipped rays could save |

The variants are the modes of `TERTIUS_PROBE_BORROW` in `screen_probe_trace.comp` (RESEARCH 289) and
`ScreenProbePass`:

| Mode | What the probes do |
|---|---|
| 0 | main's probes |
| 1 | count the cells that the borrowed rays reach, and change nothing |
| 2 | the bound: each reached cell outside a merged block traces 8 more rays, uniform over the cell, and mixes their mean with its own estimate at 8 to 1 |
| 3 | the borrowing: each borrowed ray counts as light / Q, with Q = q + N p, where q is the probe's own density at its direction and N p the pooled density, N times its own sender's density. An own ray in a reached cell counts by q + N p too, with p from the probe's own pixel's lobe. A probe on a matte pixel borrows nothing |
| 4 | mode 1, and the own rays that end in reached cells are not traced |
| 5 | mode 3 with the skip of mode 4 |

A sender is the top-left pixel of its block in this frame's G-buffer, and it counts where it lies within 2 plane
widths of the probe's tangent plane, as in the harmonics' gather. Only the block rays of the probe's own tile count.
The harmonics then gather 5 × 5 tiles of probes, so the borrowed rays reach the neighbors' irradiance too.

## Results

All runs are on aleph (RX 9060 XT, RADV), on main 06d907669 with #314's noise seeds (`TERTIUS_NOISE_SEED`). The
takes ran at 1920 × 1080, headless, so at the fixed render scale of 2/3.

### The reach

Mode 1 with `TERTIUS_PROBE_BORROW_LOG=1`, the later three quarters of each take's frames (`scripts/stats.py`):

| Scene | Probes on a glossy pixel | Probes with a reached cell | Share of the cells above reached | Reached cells per probe | Borrowed rays per reached cell |
|---|---:|---:|---:|---:|---:|
| Orbit cabin | 100% | 100% | 8.5% | 2.67 | 23.0 |
| Exit cabin | 1.5% | 3.5% | 0.24% | 0.07 | 10.4 |
| Deck | 1.7% | 4.8% | 0.57% | 0.18 | 5.4 |

In the orbit cabin every surface is glossy, and a probe's 61 borrowed rays reach 1 to 4 cells: 1 cell for 10% of the
probes, 2 for 43%, 3 for 18%, 4 for 26% and 5 or more for 3%. That is the situation check's 1 to 4 cells. In the exit
cabin and on the deck, 95% of the probes reach no cell at all, because their surfaces are rougher than 0.5.

### Noise, boil and level

The noise is each pixel's mean deviation from its own mean over the take's frames from frame 30, as a share of the
region's level, in 8-bit luma of the probes' diffuse light alone (`TERTIUS_PROBE_VIEW=1`, `scripts/noise.py`). Each
value is the mean of the five seeds 0, 37, 101, 211 and 503. The orbit takes have 120 measured frames, the others 90.

| Region | Main | Bound (mode 2) | Borrowing (mode 3) | Spread of main over the seeds |
|---|---:|---:|---:|---|
| Orbit ceiling | 0.00873 | 0.00830 | 0.00879 | 0.0070 to 0.0139 |
| Orbit cabin, whole frame | 0.01099 | 0.01074 | 0.01125 | 0.0085 to 0.0159 |
| Exit cabin floor, lower 40% | 0.01846 | 0.01837 | 0.01833 | 0.0184 to 0.0187 |
| Exit cabin, whole frame | 0.01880 | 0.01877 | 0.01873 | 0.0185 to 0.0192 |
| Deck floor, lower left quarter | 0.00447 | 0.00447 | 0.00447 | 0.0044 to 0.0046 |
| Deck, whole frame | 0.00378 | 0.00378 | 0.00378 | 0.0037 to 0.0038 |

Seed 0 of the orbit takes reads about twice the other seeds in every mode, so its window of draws holds an event of
its own. The medians of the orbit ceiling are 0.0073, 0.0070 and 0.0070.

The orbit ceiling's 7-window boil, #219's measure on the full image at −2.389 stops over a 1,200-frame take
(`docs/research/issue-243/scripts/boil_windows.py`, crop 1200:300:360:0):

| Mode | Windows | Mean ± standard error |
|---|---|---|
| Main | 0.449 0.441 0.398 0.430 0.458 0.445 0.445 | 0.438 ± 0.007 |
| Bound | 0.448 0.403 0.445 0.412 0.382 0.439 0.401 | 0.418 ± 0.010 |
| Borrowing | 0.525 0.371 0.403 0.428 0.393 0.443 0.418 | 0.426 ± 0.019 |

The level against the path trace: the orbit cabin's patches in the probe view at −1.6 stops, means of stills 8 to 23
(`docs/research/issue-242/scripts/patches.py`). The trace of #242 gives the ceiling 1.171 ± 0.013, and #242's bar is
3%, 1.136 to 1.206.

| Patch | Main | Bound | Borrowing |
|---|---|---|---|
| Ceiling | 1.158 ± 0.019 | 1.159 ± 0.024 | 1.151 ± 0.021 |
| Floor | 0.762 ± 0.025 | 0.765 ± 0.023 | 0.760 ± 0.022 |
| Back wall | 1.041 ± 0.052 | 1.058 ± 0.087 | 1.034 ± 0.065 |

The uniform-sky test of #286 (`UniformSkyReflectionTests`, 25 tests) passes in modes 0, 2 and 3. Its worst bands, as
a share of the sky, with the bar 0.97 to 1.03:

| Case | Main | Bound | Borrowing |
|---|---:|---:|---:|
| Sky 1, roughness 0.25 | 0.9854 | 0.9862 | 0.9876 |
| Sky 1, roughness 0.38 | 0.9850 | 0.9875 | 0.9913 |
| Sky 0.05, roughness 0.25 | 0.9853 | 0.9862 | 0.9869 |
| Sky 0.05, roughness 0.38 | 0.9848 | 0.9869 | 0.9901 |
| Roughness 0.5 and 0.8, both skies, level and turned 20° | 0.9838 to 0.9896 | the same | the same |

No band of any mode reads above 0.9913. The borrowing moves the glossy floors' bands toward the sky's light. At
roughness 0.5 and above the tracer traces no ray, so nothing changes.

So the level stays within the trace's band in both checks. The bound, with 8 more rays in every reached cell, lowers
the orbit ceiling's noise by 5% and its boil by 5%, about two standard errors of main's boil. The borrowing lowers the boil by 3%,
inside its standard error, and changes the noise by less than the seeds' spread. In the exit cabin and on the deck,
neither changes anything measurable.

### Pictures

The orbit cabin at −2.389 stops, and the exit cabin at −0.19 stops, main on the left and the borrowing (mode 3) on
the right, at game speed:

![The orbit cabin](pictures/orbit-main-left-borrow-right.png)

![The exit cabin](pictures/cabin-main-left-borrow-right.png)

- [videos/orbit-main-left-borrow-right.mp4](videos/orbit-main-left-borrow-right.mp4): 8 s from 2 s into the take.
- [videos/cabin-main-left-borrow-right.mp4](videos/cabin-main-left-borrow-right.mp4): the take's 2 s.

### Cost

`tools/ab-timing/ab_run.sh` on the deck (`scripts/temporal-upscale-timing.json`, `--size 1920x1080
--step-timestamps on --exposure -0.04`), 5 interleaved runs of each tree, main 06d907669 against the branch with the
mode built in as the default:

| Tree | Median GPU frame span, ms | Runs, ms | Probe rays, ms |
|---|---:|---|---:|
| Main | 8.888 | 8.894, 8.840, 8.819, 8.911, 8.888 | 2.358 |
| Count only (mode 1) | 9.482 | 9.482, 9.502, 9.477, 9.496, 9.439 | 2.974 |
| Borrowing (mode 3) | 9.633 | 9.748, 9.675, 9.447, 9.633, 9.435 | 3.031 |
| Borrowing and skipped rays (mode 5) | 9.632 | 9.457, 9.632, 9.487, 12.940, 9.768 | 3.031 |

Every run of each branch tree is slower than every run of main. The borrowing costs 0.745 ms, and the skipped rays
save nothing, as the situation check expected. Most of the cost is already in mode 1, which only reads the 64 records
and sets bits. The branch's shader holds 2 KB more of shared memory for the borrowed rays, and the count alone cost
0.62 ms of probe rays. #298 measured 0.22 ms for 768 bytes, which points to fewer probes per compute unit. This
record did not split the cost further. A leaner form could hold the borrowed rays in registers and gather them by
subgroup operations, but the gain above leaves no room for any cost.

## Verdict

No production change. The borrowed rays reach about 8% of a probe's cells on all-glossy surfaces and well under 1%
in the exit cabin and on the deck. Even the bound, which gives every reached cell 8 more rays of this frame, lowers
the orbit ceiling's noise and boil by about 5%, and leaves the exit cabin and the deck unchanged. The real borrowing
gains less, within the noise of the measures. The cheapest form measured costs 0.6 to 0.75 ms on a deck that is
already over its 8.6 ms bar, and the skipped probe rays save nothing to pay for it. #289 closes with this record.

## Files

| File | Use |
|---|---|
| `scripts/takes.sh <out> <scene> <view> <mode>:<seed>...` | the takes, in the dev shell under `tools/gpu-lock.sh --shared` |
| `scripts/orbit-noise.json` | the orbit cabin's 150-frame take of the noise |
| `scripts/noise.py <video> <crop> [first]` | the noise of a take |
| `scripts/stats.py <log>...` | the reach, from the logs of mode 1 |

The branch `research-289-probes-borrow-reflection-rays` holds the modes. The crops: the orbit ceiling 1200:300:360:0,
the exit cabin floor 1920:432:0:648 and the deck floor 960:540:0:540.
