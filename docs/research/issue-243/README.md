# Guiding the probe and cache rays by what each cache cell learned (#243)

Light through the orbit cabin's windows boils on the ceiling (#219). A window is smaller than one cell of a probe's 8 × 8 octahedral map, so the probes' steering (#223, #242) cannot aim at it, and the cache's rays (#227) do not aim at all. An oracle that aimed half of the rays at the windows took the ceiling's slow boil from 1.265 to 0.813 (`docs/research/issue-219/README.md`, "Best case of guiding", on branch `issue-219-aim-best-case`). This work learns the same aim from the rays, with no list of windows, openings or rooms.

## Terms

- **Guide**: what a cache cell learned about the directions from which light reaches its surface.
- **Aimed ray**: a ray whose direction the guide chooses.
- **Plain ray**: a ray whose direction comes from the distribution of main: the probes' cells and blocks, or the cache's cosine distribution.
- **Balance heuristic**: the weight of a ray in multiple importance sampling (MIS) when two kinds of ray sample one integral. Each ray's light is divided by the sum, over both kinds, of the count of rays of that kind times that kind's density in the ray's direction. The mean stays correct whatever share each kind takes.
- **Slow boil**: the measure of #219 (`scripts/boil.py` there): the light's slow change over the frames on a crop of the ceiling, at a fixed exposure.
- **vMF lobe**: a von Mises-Fisher distribution on the sphere: a mean direction μ and a sharpness κ. Its density at a direction ω is proportional to exp(κ μ·ω).

## The situation check

Each method below was made for a path tracer with a few samples per pixel and a denoiser. Before any build, this section names each source's situation, compares it with ours and compares its fixed cost with its gain at our ray counts.

### The sources

| Source | Scenes and light | Samples | Hardware and frame | Denoiser | Guide store | Learning | MIS | Cost and gain |
|---|---|---|---|---|---|---|---|---|
| Alber, Hanika and Dachsbacher 2025, "Real-Time Markov Chain Path Guiding for Global Illumination and Single Scattering" (I3D, MCPG) | Quake maps with no light lists: every light, direct too, is found by BSDF sampling | 2 to 4 paths per pixel at 1920 × 1080 | RX 7900 XTX, 13 to 17 ms for the whole frame | SVGF | Markov chain states at the vertices of world-space hash grids (an adaptive multi-resolution grid and a static grid), 10⁶ states in 44 MB | Each state is one vMF lobe kept as sufficient statistics (luminance-weighted mean light position, mean cosine, weight, sample count, time, velocity). A Markov chain acceptance test and a resampling from 5 neighbor states (15 in one scene) share states between cells. About 100 frames to converge. | Stochastic MIS, because the mixture that a pixel samples is random and its density is unknown | Competitive with ReSTIR DI on direct light at low sample counts, worse with many lights |
| Dittebrandt, Hanika and Dachsbacher 2020, "Temporal Sample Reuse for Next Event Estimation and Path Guiding for Real-Time Path Tracing" (EGSR) | Quake 2 RTX | 1 path per pixel at 1920 × 1080 | RTX 2080 Ti | assumed, not part of the method | A world-space octree, with a compressed directional quadtree per leaf | Adapted toward high-energy directions from the last frame's samples | Balance heuristic | 1.2 ms of updates, and the path tracing rose from 11.2 to 17.1 ms. At least 10 times less mean squared error in many scenes |
| Derevyannykh 2022, "Real-Time Path-Guiding Based on Parametric Mixture Models" (Eurographics short paper) | Falcor's Bistro and Sponza | 1 path per pixel at 1920 × 1080 | RTX 2070 | SVGF | A mixture per pixel in screen space, 8 parameters per pixel | Online fitting from the pixel's samples and from virtual point lights of neighbor pixels | Yes | Under 1.5 ms. Up to 4 times lower FLIP error |

### Our situation

- Known sources are not guided. Lamps, the sun and emissive panels are lit exactly with shadow rays, and there are tens of them. Guiding serves only the gathered light: the Earth through the windows, sunlit patches and glowing surfaces.
- One probe sits on each tile of 16 × 16 render pixels. At 2/3 of 1920 × 1080 that is 80 × 45 = 3,600 probes, each with 64 rays a frame, or about 230,000 probe rays (a quarter of a ray per render pixel). The probes steer their rays by the last frame's light of their 8 × 8 cells, keep light as harmonics of bands 0 to 2, gather the rays of the 5 × 5 tiles around them and blend each pixel over at most 12 frames. Nothing else denoises.
- The hash grid cache has 262,144 cells. Its update traces 1 cosine ray from each live cell's anchor (4 in a warm-up), and each cell keeps a running mean of at most 4 updates.
- The frame budget is 8.6 ms on aleph at 2/3 render scale. The deck took 8.52 ms on main before #246, and #246 added about 0.09 ms. So the guide has almost no room, and its cost must be measured and paid for (acceptance criterion 5).

### What carries over and what does not

| Part | Made for | Here |
|---|---|---|
| A guide in world-space hash grid cells (MCPG) | Paths that start anywhere and need a guide at every vertex | Carries over, and costs no new structure: the guide lives in the cache's own cells. A probe reads the cell at its own position, and a cache ray reads the cell of its anchor. |
| One vMF lobe from luminance-weighted sufficient statistics (Ruppert and others 2020, through MCPG) | A small store per state, a fit with no iteration | Carries over: a few floats per cell, updated by sums. A lobe's mean direction is continuous, so it can point at a window smaller than a probe's cell. |
| A Markov chain and a resampling of states between cells (MCPG) | 2 to 4 paths per pixel, where each state gets about one sample a frame and must borrow from its neighbors | Not needed. A cell under a probe gets up to 64 rays a frame from that probe alone. |
| Stochastic MIS (MCPG) | A random mixture per pixel whose density is unknown | Not needed. Each cell has one known lobe in a frame, so the plain balance heuristic with exact densities works, as in the aim experiment. |
| A discard rule: drop a lobe when the new light along it is much smaller (MCPG) | Lights that vanish, such as a muzzle flash | Carries over for criterion 4: a hatch that closes. |
| Plain rays beside the aimed rays (every source) | New lights that no guide knows yet | Carries over. The aim experiment found 50% aimed best: at 75% the boil rose to 1.607, above main. |
| A directional quadtree per octree leaf (2020) | 1 path per pixel and a budget of several ms | Rejected: its updates alone took 1.2 ms, more than all of our probes. |
| A mixture per pixel in screen space (2022) | Guiding the first bounce of each pixel | Rejected. Our probes' steering is already a guide in screen space, at the resolution of its cells. A guide per probe is lost where the view uncovers a surface, and it cannot serve the cache's rays, which start off the screen. |

### Fixed cost against gain at our ray counts

- **The cost.** An aimed ray adds one draw from a lobe and one density of it. Each ray adds one density of the lobe for its MIS weight. Each cell adds a sum of a few floats a frame. At about 230,000 probe rays and the live cache cells, that is a small share of the 0.7 ms that the probe rays already take. The reads of the cells are new memory traffic, and only a timed A/B can tell their cost.
- **The gain.** The oracle's aim is the upper bound: boil 1.265 to 0.813 with 50% aimed in both, 0.901 in the probes alone. A learned lobe can come close where one lobe covers the bright directions. Where a cell sees two bright openings in different directions, one lobe spreads between them, and a second lobe may be needed. The measurements decide that.
- **The verdict.** The parts that MCPG needs for 2 to 4 samples per pixel (the Markov chains, the resampling and the stochastic MIS) bring a fixed cost and no gain at our counts. Their core carries over cheaply: a lobe per world-space cell from sufficient statistics, MIS against plain rays, and a discard rule.

## The design

ARCHITECTURE.md, "The screen probes' guide", describes the guide in full. In short:

1. Each cache cell holds four vMF lobes, one for each quarter of the hemisphere above the cell's side. A lobe is two sums over the rays that taught it: the weighted directions R and the weights W.
2. Each probe reads the guide of the cache cell at its own surface point. When a lobe is sharp enough (mean resultant length r of at least 0.3), half of the probe's 64 rays draw their directions from the lobes. The other half follow the steering plan of #242. The balance heuristic weighs both kinds, so the guide changes only the noise, not the mean.
3. Each probe teaches its cell's guide with its 64 rays. A ray weighs its direction by f² / (D q), where f is its luminance times its cosine, D the plan's density and q the density of all rays. Integer atomics add the probes' sums, so the order of the probes does not change the guide.
4. Each frame, the cache update moves each lobe toward the probes' new sums by 0.2.
5. The cache update's rays aim by the guide of their own cell in the same way, against the cosine density.
6. A cell that a probe ray read, or a probe stood in, in this frame or the last traces 4 update rays in place of 1.

No part of this knows a window. A direction is bright whatever makes it so.

## The measurements

All takes ran on aleph (RX 9060 XT, RADV), Release, against main at 1167fc6bf with the station's `chamber` view added.

### The orbit ceiling's slow boil (criterion 1)

The take is `docs/research/issue-242/scripts/rect-lamps-warm.json` at a fixed exposure of −2.389354. The measure is `docs/research/issue-242/scripts/boil.py` ("local") on the crop 1200:300:360:0 of the ceiling, over frames 90 to 240 of the take. That is one window of 150 frames. A slow wander has few independent samples in it, so the same build gives results about 0.05 apart from one window to the next. The final numbers therefore come from `scripts/rect-lamps-long.json`, the same take with 1200 frames, and `scripts/boil_windows.py`, which applies the same measure to each of its seven windows of 150 frames after frame 90. The first window of the long take is the short take, frame for frame.

| Build | Slow boil, mean of 7 windows | Standard error | First window |
|---|---|---|---|
| main at 1167fc6bf | 1.309 | 0.026 | 1.360 |
| The branch before the review (52ed53c6e) | 0.900 | 0.015 | 0.851 |
| **The branch (ffbc6190c)** | **0.925** | **0.012** | 0.939 |
| The branch with the R2 stride of 52ed53c6e | 0.902 | 0.024 | 0.971 |
| The branch with `guideCell` on slot 0 only | 0.912 | 0.009 | 0.885 |
| The branch with the clear on anchor | 0.909 | 0.017 | 0.909 |

The three fixes of the review change the boil by less than their standard errors, so the branch keeps them because they are correct. The branch's boil is 0.71 of main's. The oracle of #219 took one window to 0.643 of its main's, and #219's 1.265 for main lies within the spread of main's windows here (1.247 to 1.440). So the guide misses the 0.90 of criterion 1 by 0.025, and it does less than the oracle's aim.

The table below is the history of the design. Each value is one 240-frame take, so it carries the noise of one window, about ±0.05.

| Variant | Slow boil, one window |
|---|---|
| main | 1.360 |
| One lobe per cell | 1.295 |
| Four lobes, 1 cache ray | 1.064 |
| Four lobes, teaching weight f / q in place of f² / (D q) | 1.035 |
| Four lobes, r at most 0.95 | 1.021 |
| Four lobes, learning rate 0.05 | 1.220 |
| Four lobes, 2 cache rays in every cell | 1.026 |
| Four lobes, 4 cache rays in every cell | 0.866 |
| No guide, 4 cache rays in every cell | 1.057 |
| Four lobes, running mean of 8 updates | 0.960 |
| Four lobes, running mean of 16 updates | 0.884 |
| No guide, running mean of 16 updates | 1.123 |
| Four lobes, 2 rays, mean of 8 | 0.903 |
| Four lobes, 4 rays within 16 m of the eye | 1.052 |
| Four lobes, 4 rays within 64 m of the eye | 0.898 |
| Four lobes, 4 rays in the cells that the probes read (52ed53c6e) | 0.851 |

The weight f / q and the clamp of r at 0.95 gained less than the noise of one window, so the branch keeps the weight f² / (D q), which targets the noise of the plain rays, and r at most 0.995.

The cache carries 63% of the ceiling's light in the orbit cabin. With the cache off, the probes' own light boils at 2.637 on main and at 2.229 with four lobes. Of the probe rays, 4.8% leave through a window when the guide aims, against 1.2% for plain rays.

The video `videos/orbit-ceiling.mp4` shows main on the left and the branch on the right, at game speed.

### An opening without glass (criterion 2)

`ProbeLevelRenderTests.Guiding.cs` lights a closed box through a hole in one wall, or through holes in two opposite walls. Nothing marks the holes. The tests show these results:

- The ceiling's lobes point at the opening within 15°. Under two openings, 9 cells in 10 hold a lobe at each.
- The guided ceiling flickers less than 0.7 times as much as the plain one. The one-lobe guide failed this under two openings: 3.1% against 2.2%.
- The guided ceiling's level matches the plain rays' within 2%.

### The level (criterion 3)

The take is `docs/research/issue-242/scripts/orbitcabin.json` at −1.6, measured with `patches.py` on the ceiling patch, against the path trace of #242.

| Variant | Ceiling | Cache off |
|---|---|---|
| Path trace | 1.171 | |
| main | 1.1532 | 0.4311 |
| Branch | 1.1528 | 0.4305 |
| Branch, `TERTIUS_PROBE_GUIDING=0` | 1.1536 | |

The branch is 1.6% under the path trace and 0.07% from plain rays. With the cache off, the branch and main differ by 0.1%. The cache-off level is under the trace's 0.531 because the cache gives the second and later bounces (#248).

### An opening that closes (criterion 4)

The take `scripts/airlock-close.json` films the airlock's chamber from the `chamber` view. The outer door closes at frame 60, and the light from outside goes. `scripts/fall.py` counts the frames after the close order until the chamber's mean level stays under 2% of its open level.

| Variant | Frames to stay under 2% | Level 300 frames after the order |
|---|---|---|
| main | 119 | 0 |
| Branch | 118 | 0 |
| Running mean of 16 updates (rejected) | 263 | 1% |
| 4 rays in every cell | 118 | 0 |
| 2 rays, mean of 8 | 164 | 0 |

Most of the 118 frames is the door's own motion. The video `videos/airlock-close.mp4` shows main on the left and the branch on the right. In the box test, the ceiling falls under 2% of its old light within 20 frames after the opening closes, with the cache's bounces off.

### The cost (criterion 5)

`tools/ab-timing/ab_run.sh`, 5 runs of each build, interleaved, at 1920 × 1080 with the dynamic render scale. The builds are main at 1167fc6bf, the branch at ffbc6190c, and the branch with `CacheReadRays` at 1 ("1 ray"), which keeps the guide and gives every cell 1 update ray. The GPU frame span excludes the capture pass.

| Scene | main | Branch | 1 ray | Branch's change | Largest passes, main → branch |
|---|---|---|---|---|---|
| Deck (`temporal-upscale-timing.json`) | 8.570 ms | 10.020 ms | 9.128 ms | +1.450 ms | cache update 0.305 → 1.317 ms, probe rays 1.758 → 2.215 ms |
| Orbit cabin (`ter-kh4g-rect-lamps-timing.json`) | 4.902 ms | 5.292 ms | 5.183 ms | +0.391 ms | probe rays 0.482 → 0.741 ms, cache update 0.060 → 0.205 ms |

Every run of each build differs from every run of the others. The orbit cabin stays well within 8.6 ms. The deck does not: main is already at 8.570 ms, and the branch adds 17% of the frame. A first A/B before the review, without the 1-ray build, gave +1.322 ms on the deck and +0.363 ms in the orbit cabin.

By share of the deck's added 1.450 ms:

- 67% (0.966 ms, the cache update of the branch less that of the 1-ray build) is the 3 extra rays of the cells that the probes read. On the deck, almost every live cell is one that the probes read: 4 rays in every cell cost +1.539 ms in an earlier A/B, so the rule saves only about 0.2 ms there.
- 3% (0.045 ms) is the guide's work in the cache update: the fold of the lessons, the aimed draws and the densities.
- 32% (0.457 ms) is the probe rays: the read of the guide's cell with its visibility check, the aimed rays' draws and densities, and the teaching sums.
- The other passes together saved about 0.02 ms.

What can pay for it:

1. Give the 4 rays only to the cells whose light is noisy. A cell can keep the variance of its updates beside its mean. The deck's cells are lit broadly by lamps and sun, and their 1-ray light is already quiet. The orbit cabin's hull cells, lit by a small bright Earth, are not. This targets the 0.966 ms where it buys nothing.
2. Time `GuideShare` at 0 to split the probe rays' 0.457 ms into learning and aiming, and then cut the larger part. A probe could teach every other frame, for example.
3. If neither is enough: a running mean of 16 updates costs almost nothing and gave 0.884 in one window, but a closed room keeps 1% of its light for over 300 frames.

## Rejected designs

| Design | Result | Why it lost |
|---|---|---|
| One lobe per cell | 1.295 | The ceiling sees windows in both side walls. Their directions cancel in one mean: r ≈ 0.5, pointing at the floor. |
| Remembered directions: each cell keeps the brightest directions its rays found, and aims small cones at them (`remembered-directions.patch`) | 1.437 with f / q weights, 1.223 to 1.253 with f² and κ of 20 to 50 | More rays found the windows (9.2% against 1.9%), but the cones' density was too sharp for the balance heuristic. A ray that missed a cone carried a large weight. |
| A longer running mean in the cache (16 updates) | 0.884 | Cheap, but the light of a closed room lingers: 263 frames to fall, and 1% left after 300. |
| 4 cache rays within 16 m or 64 m of the eye | 1.052 and 0.898 | The probe rays through the windows read cells far outside the hull. A distance does not find the cells that matter. The probes' own reads do. |
| A discard rule (MCPG): drop a lobe when the new light along it is much smaller | not built | The learning rate of 0.2 follows a closed opening within a few frames, and the airlock falls as fast as on main. The rule would add a second path for the same job. |

## Deviations from the plan

- The cache's update rays aim by the guide, but they do not teach it. Only probes teach. A cell that no probe stands in has no guide and traces plain rays.
- A learning rate of 0.2 per frame replaces the discard rule of the situation check.
- The cache's 4 rays per cell are new. The plan did not foresee that 63% of the ceiling's light passes through the cache, and that the cache's own noise limits the gain.
- The fixed cost is larger than the situation check expected: 1.45 ms on the deck, two thirds of it in the cache's extra rays.

## Reproduction

All commands run in the dev shell at the root of the branch, after `dotnet build src/Tertius.Demo -c Release`. Run each take under `tools/gpu-lock.sh --shared`. Build the base from main at 1167fc6bf with the station's `chamber` view (`src/Tertius.Demo/DemoScenes.Station.cs`).

```bash
demo=src/Tertius.Demo/bin/Release/net11.0/Tertius.Demo.dll
# Slow boil on the orbit ceiling
dotnet $demo --script docs/research/issue-242/scripts/rect-lamps-warm.json --headless --out out/warm \
  --exposure -2.389354 --video warm.mkv --fps 60
python3 docs/research/issue-242/scripts/boil.py warm.mkv 1200:300:360:0
# The same over seven windows of a 1200-frame take
dotnet $demo --script docs/research/issue-243/scripts/rect-lamps-long.json --headless --out out/long \
  --exposure -2.389354 --video long.mkv --fps 60
python3 docs/research/issue-243/scripts/boil_windows.py long.mkv 1200:300:360:0
# Level on the ceiling, cache on and off
TERTIUS_PROBE_VIEW=1 dotnet $demo --script docs/research/issue-242/scripts/orbitcabin.json --headless --out out/patch \
  --exposure -1.6 --in-flight 1 --bloom off
TERTIUS_PROBE_VIEW=1 TERTIUS_PROBE_CACHE=0 dotnet $demo --script docs/research/issue-242/scripts/orbitcabin.json \
  --headless --out out/patch-nc --exposure -1.6 --in-flight 1 --bloom off
# The airlock closes
dotnet $demo --script docs/research/issue-243/scripts/airlock-close.json --headless --out out/air \
  --exposure -7.953238 --video air.mkv --fps 60
python3 docs/research/issue-243/scripts/fall.py air.mkv
# Cost
DEMO_ARGS='--size 1920x1080 --video none --step-timestamps on --exposure -0.04' bash tools/ab-timing/ab_run.sh \
  out/ab-deck scripts/temporal-upscale-timing.json 5 base=<main tree> guide=.
DEMO_ARGS='--size 1920x1080 --video none --step-timestamps on --exposure -2.3' bash tools/ab-timing/ab_run.sh \
  out/ab-orbit scripts/ter-kh4g-rect-lamps-timing.json 5 base=<main tree> guide=.
```

`TERTIUS_PROBE_GUIDING=0` turns the guide off. The cache's 4 rays stay.
