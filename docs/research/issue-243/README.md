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
