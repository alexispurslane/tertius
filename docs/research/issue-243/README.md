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
2. Each probe reads the guide of the cache cell at its own surface point (slot 0 of the point's key). When a lobe is sharp enough (mean resultant length r of at least 0.3), half of the probe's 64 rays draw their directions from the lobes. The other half follow the steering plan of #242. The balance heuristic weighs both kinds, so the guide changes only the noise, not the mean.
3. Each probe teaches its cell's guide with its 64 rays. A ray weighs its direction by f² / (D q), where f is its luminance times its cosine, D the plan's density and q the density of all rays. Integer atomics add the probes' sums, so the order of the probes does not change the guide.
4. Each frame, the cache update moves each lobe toward the probes' new sums by 0.2.
5. The cache update's ray aims by the guide of its own cell in the same way, against the cosine density.
6. Each cache cell traces 1 update ray, as on main, and its light is a running mean of 8 updates in place of 4.

No part of this knows a window. A direction is bright whatever makes it so.

## The measurements

All takes ran on aleph (RX 9060 XT, RADV), Release, against main at 1167fc6bf with the station's `chamber` view added. The final branch is the head of this PR.

### The orbit ceiling's slow boil (criterion 1)

The take is `docs/research/issue-242/scripts/rect-lamps-warm.json` at a fixed exposure of −2.389354. The measure is `docs/research/issue-242/scripts/boil.py` ("local") on the crop 1200:300:360:0 of the ceiling, over frames 90 to 240 of the take. That is one window of 150 frames. A slow wander has few independent samples in it, so the same build gives results about 0.05 apart from one window to the next. The final numbers therefore come from `scripts/rect-lamps-long.json`, the same take with 1200 frames, and `scripts/boil_windows.py`, which applies the same measure to each of its seven windows of 150 frames after frame 90. The first window of the long take is the short take, frame for frame. The measure of criterion 1 is the boil as a share of main's.

| Build | Slow boil, mean of 7 windows | Standard error | Share of main's |
|---|---|---|---|
| main at 1167fc6bf | 1.309 | 0.026 | 1 |
| **The branch: 1 cache ray, mean of 8** | **0.941** | **0.019** | **0.72** |
| 4 cache rays in the cells that the probes read, mean of 4 (ffbc6190c) | 0.925 | 0.012 | 0.71 |
| The same before the review (52ed53c6e) | 0.900 | 0.015 | 0.69 |

The oracle of #219 took one window to 0.643 of its main's. #219's 1.265 for main lies within the spread of main's windows here (1.247 to 1.440).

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

With the cache off, the probes' own light boils at 2.637 on main and at 2.229 with four lobes, in one window each. Of the probe rays, 4.8% leave through a window when the guide aims, against 1.2% for plain rays.

The video `videos/orbit-ceiling.mp4` shows the 1200-frame take, main on the left and the branch on the right, at game speed.

### The cache's noise

In the orbit cabin, 63% of the ceiling's light passes through the cache: the probe rays through the windows hit the hull outside, and the cache gives that hull's light. So the cache's own noise limits what the guide can quiet. The first branch traced 4 update rays in the cells that the probes read, and that cost 0.97 ms on the deck. Five cache rules, each with the guide, measured over seven windows, with the airlock's frames to darken (see criterion 4) and the cache update's added time on the deck:

| Cache rule | Slow boil | Share of main's | Airlock frames | Deck, cache update |
|---|---|---|---|---|
| 4 rays in the cells that the probes read, mean of 4 | 0.925 ± 0.012 | 0.71 | 118 | +1.00 ms |
| (a) 1 ray, mean of 16 | 0.915 ± 0.037 | 0.70 | 261 | +0.04 ms |
| (b) 2 rays in the cells that the probes read, mean of 8 | 0.901 ± 0.013 | 0.69 | 164 | +0.40 ms |
| (c) 4 rays in those cells only while one update ray's standard deviation exceeds the cell's light, mean of 4 | 0.946 ± 0.012 | 0.72 | 118 | +0.93 ms |
| **1 ray, mean of 8 (the branch)** | **0.941 ± 0.019** | **0.72** | **163** | **+0.04 ms** |

Rule (c) kept a second moment per cell. On the deck almost every cell the probes read was noisy by that test, so it saved only 0.07 ms. Rule (a) let the chamber's light linger. The branch takes the cheapest rule that keeps the darkening within 1.5 times main's.

### An opening without glass (criterion 2)

`ProbeLevelRenderTests.Guiding.cs` lights a closed box through a hole in one wall, or through holes in two opposite walls. Nothing marks the holes. The tests show these results:

- The ceiling's lobes point at the opening within 15°. Under two openings, 9 cells in 10 hold a lobe at each.
- The guided ceiling flickers less than 0.7 times as much as the plain one. The one-lobe guide failed this under two openings: 3.1% against 2.2%.
- The guided ceiling's level matches the plain rays' within 2%.
- With the cache's bounces on, the ceiling's cache cells hold 0.993 of their light with plain rays.

### The level (criterion 3)

The take is `docs/research/issue-242/scripts/orbitcabin.json` at −1.6, measured with `patches.py` on the ceiling patch, against the path trace of #242.

| Variant | Ceiling | Cache off |
|---|---|---|
| Path trace | 1.171 | |
| main | 1.1532 | 0.4311 |
| Branch | 1.1506 | 0.4300 |
| Branch, `TERTIUS_PROBE_GUIDING=0` | 1.1494 | |

The branch is 1.7% under the path trace and 0.1% from plain rays. With the cache off, the branch and main differ by 0.3%. The cache-off level is under the trace's 0.531 because the cache gives the second and later bounces (#248).

### An opening that closes (criterion 4)

The take `scripts/airlock-close.json` films the airlock's chamber from the `chamber` view. The outer door closes at frame 60, and the light from outside goes. `scripts/fall.py` counts the frames after the close order until the chamber's mean level stays under 2% of its open level.

| Variant | Frames to stay under 2% | Level 300 frames after the order |
|---|---|---|
| main | 119 | 0 |
| **Branch: 1 ray, mean of 8** | **163** | 0 |
| 4 rays in the cells that the probes read, mean of 4 | 118 | 0 |
| 1 ray, mean of 16 (rejected) | 261 | 1% |
| 2 rays, mean of 8 | 164 | 0 |

Most of main's 119 frames is the door's own motion. The longer mean adds 44 frames, 1.37 times main's. The video `videos/airlock-close.mp4` shows main on the left and the branch on the right. In the box test, the ceiling falls under 2% of its old light within 20 frames after the opening closes, with the cache's bounces off.

### The cost (criterion 5)

`tools/ab-timing/ab_run.sh`, 5 runs of each build, interleaved, at 1920 × 1080 with the dynamic render scale. The GPU frame span excludes the capture pass.

| Scene | main | Branch | Change | Passes, main → branch |
|---|---|---|---|---|
| Deck (`temporal-upscale-timing.json`) | 8.734 ms | 9.092 ms | +0.358 ms | probe rays 1.767 → 2.129 ms, cache update 0.307 → 0.351 ms |
| Orbit cabin (`ter-kh4g-rect-lamps-timing.json`) | 5.048 ms | 5.303 ms | +0.255 ms | probe rays 0.485 → 0.716 ms, cache update 0.062 → 0.100 ms |

Every run of each build differs from every run of the other. main's deck itself measures 8.57 to 8.73 ms from run to run of the A/B, above the 8.6 ms budget.

The probe rays' cost on the deck, in ms over main. The first three rows come from one A/B, the last from another. The probe rays' pass does not depend on the cache's rule.

| Build | Probe rays |
|---|---|
| The guide off (`TERTIUS_PROBE_GUIDING=0`): the gather of each cell's rays by their end cell | +0.250 |
| The guide learns but does not aim (`GuideShare` at 0) | +0.429 |
| The guide learns and aims | +0.475 |
| The same, with the guard ray of `guideCell` removed | +0.36 |

So the learning cost 0.18 ms, the aim 0.05 ms, and the guard ray of `guideCell`, which kept a probe behind a thin wall from teaching the other side's guide, about 0.12 ms (0.112 ms in this trace, 0.135 ms in the mask trace below). The branch drops the guard ray: the balance heuristic keeps such a probe's light right. Two changes that were meant to make the trace faster made it slower on RADV, and the branch does not keep them:

| Trace | Deck, probe rays |
|---|---|
| Each cell scans the 64 rays for its own (the branch) | +0.363 ms |
| Each ray ORs its bit into a mask of its end cell, and each cell visits its mask | +0.480 ms |
| The same, and the lesson summed in parallel in 16 parts per quarter | +0.693 ms |

## Rejected designs

| Design | Result | Why it lost |
|---|---|---|
| One lobe per cell | 1.295 | The ceiling sees windows in both side walls. Their directions cancel in one mean: r ≈ 0.5, pointing at the floor. |
| Remembered directions: each cell keeps the brightest directions its rays found, and aims small cones at them (`remembered-directions.patch`) | 1.437 with f / q weights, 1.223 to 1.253 with f² and κ of 20 to 50 | More rays found the windows (9.2% against 1.9%), but the cones' density was too sharp for the balance heuristic. A ray that missed a cone carried a large weight. |
| 4 cache rays in the cells that the probes read | 0.71 of main's boil | It cost 1.0 ms on the deck. |
| Cache rays by the noise of each cell's updates | 0.72 of main's boil | The deck's cells were noisy too, so it cost 0.93 ms. |
| A running mean of 16 cache updates | 0.70 of main's boil | The light of a closed room lingered: 261 frames to fall. |
| 4 cache rays within 16 m or 64 m of the eye | 1.052 and 0.898, one window | The probe rays through the windows read cells far outside the hull. A distance does not find the cells that matter. |
| A discard rule (MCPG): drop a lobe when the new light along it is much smaller | not built | The learning rate of 0.2 follows a closed opening within a few frames. The rule would add a second path for the same job. |

## Deviations from the plan

- The cache's update rays aim by the guide, but they do not teach it. Only probes teach. A cell that no probe stands in has no guide and traces plain rays.
- A learning rate of 0.2 per frame replaces the discard rule of the situation check.
- The cache's running mean grows from 4 to 8 updates. The plan did not foresee that 63% of the ceiling's light passes through the cache, and that the cache's own noise limits the gain.
- The guide costs 0.36 ms on the deck. The situation check expected a small share of the 0.7 ms of the probe rays. Most of the cost is the gather of each cell's rays by their end cell, which aimed rays need, and the learning.

## Reproduction

All commands run in the dev shell at the root of the branch, after `dotnet build src/Tertius.Demo -c Release`. Run each take under `tools/gpu-lock.sh --shared`. Build the base from main at 1167fc6bf with the station's `chamber` view (`src/Tertius.Demo/DemoScenes.Station.cs`).

```bash
demo=src/Tertius.Demo/bin/Release/net11.0/Tertius.Demo.dll
# Slow boil on the orbit ceiling, one window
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

`TERTIUS_PROBE_GUIDING=0` turns the guide off. The cache's mean of 8 stays.
