# The cost of the light field's per-pixel read (#137)

Issue #137 asks for a cheaper per-pixel read of the cell-center light field of pull request #129. This record splits the read's cost in the cabin and gives the result of three restructurings of the corner lines. None of the three made the read cheaper.

## How the read works

The ray plan (`screen_trace_plan.comp`) calls `leavingLightOf` for each traced pixel. `leavingLightOf` calls `applyLightVolumeSplit`, which reads one or two levels of the light volume through `volumeSampleLobes`. The reflection rays call `missLightOf` on a miss, and `missLightOf` reads the volume's transmission through `volumeTransmissionAt`, which also calls `volumeSampleLobes`.

For each level, `volumeSampleLobes` takes the eight cells around the pixel's place (the corner cells) and keeps the ones whose center lies in front of the surface. For each such corner it tests one line from a start 0.25 cell in front of the surface to the corner cell's center (`planeSegmentBlocked`). The test walks the cells that the line crosses and tests each plane of each cell. A corner counts only when no plane blocks its line. In this record, "a line" is one such test.

## Setup

- Machine: aleph, RX 9060 XT on RADV, the GPU lock held alone.
- Script: `scripts/ter-kh4g-cabin-timing.json`, 1920 × 1080 output at the headless default of 2/3 render scale.
- Method: `tools/ab-timing/ab_run.sh` from the branch `retire-runpod-use-aleph`, a warm-up and 3 interleaved rounds per run. Each number is the median of the three runs' medians, in ms.
- Trees: the #129 head `8b9f8780d` in `/home/alexis/.t3/worktrees/tertius/research-137-base` (and in the #137 worktree before any change), and copies of the same commit with one shader change each (the switches below).
- The screen tracer is the sum of the passes `ray plan`, `reflection rays`, `accumulate indirect specular`, `screen trace resolve` and `reflection share`. The frame span leaves out the `capture` pass.

## The breakdown

| Tree | What it changes | Ray plan | Reflection rays | Screen tracer | Frame span |
|---|---|---|---|---|---|
| #129 head | nothing | 0.904 | 0.304 | 1.558 | 7.995 |
| no lines | every front corner counts, with no line | 0.279 | 0.164 | 0.795 | 7.186 |
| first plane only | each walk tests only the first plane of a cell | 0.641 | 0.236 | 1.226 | 7.445 |
| no transmission | `missLightOf` reads no transmission | 0.903 | 0.155 | 1.407 | 7.812 |
| one level | the first level with a share takes the whole weight | 0.817 | 0.300 | 1.467 | 7.879 |
| no lobes | the corners add a constant, not the six lobes | 0.753 | 0.299 | 1.398 | 7.766 |

Main's ray plan took 0.268 ms in the same scene (main `e976759db` against `8b9f8780d`, the brief of #137). The issue measured main's screen tracer at 0.76 ms. So the criterion of #137 allows the cabin's screen tracer up to about 1.06 ms, and the #129 head takes 1.558 ms.

What the switches show, in the cabin:

1. The corner lines cost almost all of the read's growth: 0.625 ms of the ray plan (0.904 − 0.279). Without them, the ray plan costs 0.011 ms more than main's.
2. The walk itself costs about 0.36 ms of the 0.625 ms: its setup, its steps and one plane per cell (0.641 − 0.279). The other planes of the crossed cells cost about 0.26 ms (0.904 − 0.641).
3. The transmission on missed reflection rays costs 0.149 ms (0.304 − 0.155). Its own corner lines cost 0.140 ms of that (0.304 − 0.164).
4. The second level costs 0.087 ms. The lobe reads cost 0.151 ms, but main's reader reads the same lobes.

RADV's shader statistics (`RADV_DEBUG=shaderstats`) give the ray plan 144 vector registers and 10 waves per SIMD on the #129 head. Without the lines it takes 108 registers and 14 waves. The occupancy loss alone does not explain a factor of 3 in the pass.

## Three restructurings that did not help

Each one keeps the result of every line, so the picture does not change. Each was timed against the #129 head in the same way.

| Prototype | Idea | Ray plan | Reflection rays | Screen tracer |
|---|---|---|---|---|
| separated lines | Before the walks, test each plane of the 2 × 2 × 2 block of corner cells against the line's two ends. Walk only the lines whose ends are not clearly on one side of every plane. | 1.027 | 0.327 | 1.703 |
| one pass over the block | Decode each plane of the block once and test it against every line that enters its cell, with the line's part of the cell from three crossing times that all lines share. No walk. | 1.011 | 0.325 | 1.684 |
| block per wave | As the last one, but the wave takes one block at a time (`subgroupBroadcastFirst`), so that each plane's decode and its distances to the eight corner centers are uniform. Each lane does one dot product and a mask test per plane. | 0.920 | 0.400 | 1.670 |

The three have the same reason. The walk pays only for the planes of the cells that a line crosses. Each prototype pays for every plane of the whole block, eight cells, and the cabin's cells hold many planes. The block per wave also made the reflection rays slower, because the transmission read of a ray's pixel shares no block with its neighbors. `prototype-block-per-wave.patch` holds the last prototype against `8b9f8780d`.

The candidate "skip the plane tests when a line crosses no cell that holds planes" does not apply to a screen pixel. The pixel lies on a surface, and the cell that holds the surface holds that surface's planes, so the start's cell holds planes almost always. "Share the corner work among the lobes" is already in place: one line serves the diffuse and the glossy lobes. "Skip a level whose read share is 0" is in place too.

## What remains

The cabin's screen tracer must lose about 0.50 ms more. These are the options:

1. The transmission on a miss can take the ray plan's corner results. The ray plan already tests the lines of the same pixel at the same place, and the visibility of a corner does not depend on the ray's direction. With 8 bits per level in a new 32-bit image, a miss reads the lobes only. The result stays the same. The switches put the gain at about 0.14 ms (0.304 → about 0.164).
2. A read at a lower rate, for example one line test per 2 × 2 pixels with an upsample by depth and normal, would cut most of the 0.625 ms. It changes the picture at the edges of walls, so it needs stills and a walk film.
3. A per-cell visibility record that a volume pass makes once per frame, as main's reader had, would remove the lines from the pixels. That changes the volume's own passes, which #137 leaves out.

## What came of the options

The parent's decisions of 2026-12-07 took the options in this order: option 1, then a 2 × 2 quad split in place of option 2, and option 2 only if the quad split failed. Option 3 is out, because a per-cell record loses the pixel's own place in the cell, and #129 exists to fix the leaks that come from that loss (#100, #68).

### Option 1: the miss reuses the plan's corners

This is commit d9c36dda0. The ray plan stores the corners that count, 8 bits per level, in an R32_UINT image (`ScreenTraceImages.VolumeCorners`). A miss blends its transmission from them and tests no line. Stills of the seated person, the cabin, the cockpit and the deck match the #129 head 8b9f8780d to the bit.

The cabin, 3 interleaved rounds against the #129 head on the same machine:

| Pass | #129 head | Option 1 |
|---|---|---|
| Ray plan | 0.903 ms | 0.811 ms |
| Reflection rays | 0.304 ms | 0.162 ms |
| Frame span | 7.969 ms | 7.737 ms (−0.232 ms) |

The ray plan also lost 0.092 ms, more than the switches foretold.

### The quad split

`prototype-quad-split.patch` applies on d9c36dda0. The ray plan lays each 4 invocations of a subgroup on a 2 × 2 pixel block. On each level, a quad whose 4 pixels read the level from one base cell, with geometric normals within a cosine of 0.99 and line starts within 1/8 cell of the first pixel's, deals the union of their front corners' lines among its 4 lanes. Each lane walks its share from its own start, and the quad shares the results through `GL_KHR_shader_subgroup_quad` swaps. Each pixel keeps its own front test, trilinear weights and lobe reads.

It failed on both counts:

- It saved only 0.036 ms in the cabin's ray plan beyond option 1 (0.811 → 0.775 ms).
- It changed the picture. A corner's line flips from clear to blocked over less than a pixel, where the start passes near a plane, and one result per quad turns that edge into 2 × 2 steps. The cabin's ceiling crease got a dark staircase, and the edges of the dark patches on the seated person's neck became jagged. The largest differences from the #129 head: seated 188 levels (0.74 % of the pixels by more than 2 levels), cabin 58 (0.48 %), cockpit 104 (0.21 %), deck 4 (0.0001 %).

The coherence test cannot see such an edge, because depth and normal stay smooth across it: the edge is in visibility, not in geometry. For the same reason option 2 is out. It comes from half-rate diffuse light with a denoiser after it, where an upsample by depth and normal finds the edges that matter. Here it would find none of them, and the picture already draws at 2/3 scale before FSR.

A temporal spread of the lines, a quarter of each pixel's lines per frame with the rest reprojected, is out too: visibility that lags under motion lets light through a moving occluder for a few frames, and that is a trail.

### What remains

About 0.26 ms of the cabin's screen tracer over the limit of #137. A cheaper walk inside each cell (the "first plane only" switch put the ray plan at 0.641 ms) waits for the fix of #129's plane test: if the 4 × 4 mask's columns cause the stair-step patch behind the seated person, the mask may become filtered coverage, and corner visibility fractional.

`breakdown-switches.patch` holds the five switches of the breakdown, each against 8b9f8780d.
