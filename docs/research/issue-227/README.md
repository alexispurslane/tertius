# More bounces for the screen probes from a world-space hash grid cache (#227)

The screen probes of #223 give one bounce of light. A probe's ray meets a surface, and that hit takes only the direct light of the lamps, the sun and the glow. So a place that gets most of its light after two or more bounces stays too dark. This work adds a cache of indirect light in world space, stored in a hash grid. A probe ray's hit adds the light that its surface received in earlier frames, and each frame adds one more bounce.

No Unreal Engine source code was read or used for this work.

## The situation check

Before the build, this section names the situation that GI-1.0 was made for and compares it with ours.

Source: Boissé and others, "GI-1.0: A Fast and Scalable Two-Level Radiance Caching Scheme for Real-Time Global Illumination", AMD, 2022 (arXiv 2310.19855), and its code in AMD's Capsaicin (`src/core/src/render_techniques/gi1/`, MIT).

### What GI-1.0 was made for

| Aspect | GI-1.0 |
|---|---|
| Scenes | Four test scenes of 99 thousand to 9.0 million triangles (section 5, table 1): a gas station, a flying world and two kitchens. The paper does not give their light counts. Its direct light samples many lights through a world-space light grid and ReSTIR reservoirs (section 2.3), so it expects scenes with too many lights to loop over. |
| Hardware | Radeon RX 6900 XT and RTX 3080 at 1080p, DXR 1.1. Total GI time 1.9 to 3.1 ms on the AMD card, of which "caching and sampling" takes 1.0 to 1.7 ms (table 1). |
| Ray budget | A quarter of a ray per pixel for the screen probes. |
| Quality target | No path-traced reference and no metric. The paper accepts "small amounts of noise", a darkening bias from its simple ReSTIR, ringing in dark areas, and low-frequency boiling (sections 2.3.1, 2.4.3, 3.1). It states no limit for leaks or flicker. |
| Systems it depends on | Its own spatiotemporal denoiser per pixel (section 2.4.3), probe reprojection and a hysteresis blend of the probes (2.1.1, 2.1.4), a 7 × 7 probe blur (2.1.6), and world-space ReSTIR with a light grid for the hits' direct light (2.3). |
| What the cache stores | Outgoing radiance at the probe rays' hits, keyed by the hit's position and the ray's direction, both quantized (2.2.1). Capsaicin quantizes the direction to a lattice of 5 steps per axis. A cell's size grows with its distance from the eye in steps of powers of two. |
| What fills a cell | The lit hits of the probe rays, blended over frames (2.2.3). The hit's light is the reprojected light of the last frame's screen where that works, else light sampling (2.2.4). |
| Its multiple bounces | "Temporal radiance feedback": a hit that the last frame saw on screen takes that frame's lit pixel, which already held its indirect light. Section 6.1 says that this "only really works when the contributing reflector is visible inside the previous frame", and that interiors suffer. |
| Leaks | The paper names the cause: a cell merges near places and parallel directions (2.2.2). It adds the bit `ray length < cell size` to the key, which fixes its example. It does not claim to remove leaks in general. |

### Our situation

| Aspect | Tertius |
|---|---|
| Scenes | Ship interiors and halls with tens of lights. The direct pass loops over every light exactly (`directLight`), with shadow maps, and #223's hits use the same loop. |
| Hardware | RX 9060 XT on aleph (RADV), with Vulkan ray query. The budget is 8.6 ms for the whole frame at 2/3 render scale (1280 × 720 for a 1080p output). #223's probes and their ray scene cost about 2.2 ms. The exit cabin draws in 7.5 ms and the deck in 7.9 ms. |
| Ray budget | 64 rays per 16 × 16 tile, so a quarter of a ray per render pixel, the same as GI-1.0's. |
| Quality target | Looks good and stays still. The user rejects leaks through walls, blotches, and blocks at the size of a cell (the light volume failed this way with cells of 0.25 to 1 m). The path trace of #208's study is the reference for the exit cabin. |
| Systems it depends on | No denoiser beyond the probes' own filters: the spatial filter of the probe cells, the spherical harmonics, and the pixels' temporal history of at most 12 frames. |
| The scenes that need more bounces | Interiors. The exit cabin's back room and the orbit cabin's floor get their light from surfaces that are often off screen or behind the camera. |

### What applies to us, and why

1. **The data structure applies.** A hash table of cells that are allocated when a hit first needs them and freed when no hit reads them for some frames. Each cell's size grows with its distance from the eye in steps of powers of two. This fits our scenes. The memory follows the surfaces that the rays meet, not the volume of the scene. The light volume's grid needed a box around the eye and lost the light at its border (#208).
2. **GI-1.0's multiple bounces do not apply.** Its feedback works only where the reflecting surface was on screen in the last frame. Our dark places are interiors whose reflecting surfaces are often behind the camera. So our cells trace their own rays. Each cell keeps one point on its surface, and a few rays from that point each frame gather the light that reaches the surface. A hit of those rays reads the cache in turn, so each frame adds one bounce, on screen or off.
3. **GI-1.0's reason to cache a hit's direct light does not apply.** GI-1.0 caches because its many lights make the direct light of a hit noisy and costly. We have tens of lights. Our hits compute their direct light exactly each frame, as in #223. So the cache holds only the indirect light, as irradiance on the cell's surface. The direct light stays sharp, with its shadows, and only the second and later bounces are blurred to the size of a cell.
4. **GI-1.0's key does not meet our leak rule.** Its key is a position and a ray direction. A cell at the foot of a thin wall holds the floor on both sides of the wall, and rays of one direction meet both. GI-1.0 tolerates such leaks. We do not. Our key is the position, the side of the surface (its normal, in one of 26 directions), and a slot, and every read checks the cell's point by a short ray. See "Design".
5. **Its denoiser does not apply, and we need none for the cache.** A pixel never reads the cache. Only the probe rays' hits read it, and each probe averages 64 rays over many cells before its own filters. So the blocks of the cells and their noise go through the same filters as #223's light.
6. **The cost scales with our sizes.** GI-1.0's cache update takes part of 1.0 to 1.7 ms at its scene sizes. Our update rays are a few per cell, and the active cells number some tens of thousands in a cabin. The rays of #223 cost about 5.7 µs per thousand rays with hit lighting (1.3 ms for 230 thousand). So a budget of about 50 thousand update rays costs about 0.3 ms. The time of each new step is measured under "Cost".

Verdict: GI-1.0's hash grid applies as a store. Its way of getting more bounces and its key do not apply to our interiors and our leak rule. We fill the cells with their own rays and guard every read with a ray.

## Design

ARCHITECTURE.md, "The screen probes' cache", describes the cache as built. This section gives the choices and the reasons for them.

```mermaid
flowchart LR
    R[probe rays<br/>screen_probe_trace.comp] -- hit reads cell,<br/>claims an anchor --> C[(hash grid cache)]
    C -- last frame's light --> R
    C --> S[cache sweep<br/>free, anchor, list]
    S --> U[cache update<br/>1 ray per anchor]
    U -- hit reads cell --> C
    U -- this frame's light --> C
    R --> P[probe filter, harmonics,<br/>pixel integration]
```

1. Only hits read the cache. A pixel takes its light from the probes, as in #223. The cache only adds light to each probe ray's hit. So the size of a cell never shows on a surface in view. It is averaged by 64 rays per probe and the probes' filters first.
2. The cache holds irradiance, not radiance by direction. A hit's own direct light stays exact, from the light loop. The cache adds only the hit's indirect diffuse light, `diffuseColor / π` times the cell's irradiance. Indirect diffuse light varies slowly, so one value per cell and side is enough.
3. The key is the cube, the side of the surface and a slot. The side is the normal rounded to 26 directions. Opposite faces of a wall never share a cell.
4. Every read is guarded by a ray to the cell's anchor. The two floors at the foot of a thin wall face the same way and fall in the same cube. The ray from one floor to the other floor's anchor meets the wall. So the reader goes to slot 1, which takes its own anchor on its own side. A third surface in the same cube, side and slots gets no cache light. It keeps its direct light and #223's first bounce, and loses only the later bounces. That is the safe failure.
5. The cells fill themselves. Each anchored cell traces one cosine-weighted ray per frame from its anchor. The ray's hit is lit as a probe hit, including its own cache read. So each frame adds one bounce, and off-screen surfaces get their light too. GI-1.0's screen feedback could not do this in interiors.
6. The anchor does not depend on the GPU's order. The lowest ray index among the claiming rays wins, and the sweep sets it. The light keeps two copies by the frame's parity, so the update never reads a value that another invocation wrote in the same frame. The update picks its half of the cells by the key's parity, not by the cell's index: the index depends on the order of the inserts, and an earlier build that used it drew 172,779 of 230,400 floats differently in two runs of the same frames. Same machine, same frames, held by `TheSameFramesDrawTheSameImageTwiceWithTheCacheOn`. One order dependence remains: when more new keys than free cells meet in one bucket in one dispatch, the order decides which keys get a cell. The same test found a fault of #223: `hitTexture` read a texture's size through a combined `sampler2D` of a nonuniform index, and RADV gave a lane the size of another lane's texture, so a hit took a wrong mip level. The probes' lanes always group the same way and hid it. The update's lanes follow the order of the active list, so its images differed from run to run. The size now comes from the samplerless `textureSize`. Neither fix alone made the images equal.
7. A cell averages at most 4 updates, and half of the cells update in each frame. More samples give less noise but a long lag, because every bounce waits for the cell before it. With 32 samples and every cell in every frame, the orbit cabin's floor still grew after 460 frames. With 8, it reached its level in about 80 frames. Half the cells with 4 samples follow at the same pace and cost 0.075 ms less. The floor's change between frames, at a fixed exposure, is 0.07, 0.13 and 0.20 luma levels for the three.
8. Cells grow with the distance from the eye: the power of two at or below 1/16 of the distance, and at least 1/8 m. The first build had cells half as large (1/32 of the distance, at least 1/16 m) and 2 update rays per cell, and its update took 1.84 ms in the exit cabin. The present sizes, 1 ray, and the keys in their own array cut it to 0.42 ms. The indirect diffuse light of the exit cabin's three patches changed by at most 3%.
9. Each guard ray runs a quarter of the cell's side above the two surfaces. At the height of the rays' origin offset, a guard ray grazes the floor and walks the boxes of all its triangles. The lifted ray costs 0.06 ms less on the deck. A wall still blocks it. A step lower than the lift does not, and light across a low step is no leak.
10. A cell lives while it lights the view. A probe ray's read keeps it alive, and so does the read of the update ray of a cell that a probe ray read in the last 30 frames. An earlier build let any read keep a cell alive. Then the cells of a closed room kept each other alive through their update rays after the camera left, and their update cost stayed: 2,027 cells in the test `TheCellsOfARoomThatTheCameraLeftAreFreed`, where the present rule frees all of them within 60 frames. The rule changed no patch of the stills by more than its noise.

## Pictures

Each still is a frozen world. Left: #223's probes (`TERTIUS_PROBE_CACHE=0`). Middle: the probes with the cache. Right: #208's path trace, the base frame with its indirect diffuse light replaced by the traced light of up to 8 bounces. All three are at one exposure, the trace's own.

- `pictures/exit-cabin.jpg`: the exit cabin at −0.004 stops.
- `pictures/orbit-cabin.jpg`: the orbit cabin at −1.6 stops.

The trace's picture of the exit cabin is brighter than both of ours in the back room and on the cockpit floor. That light is not diffuse bounce light. In #208's frame, the old base's indirect specular light gives 0.156 of the cockpit floor's 0.19 (81%) and 0.20 of the back wall's 0.27. That is #197's flood of the far map. So the pictures compare the look, and the table below compares like with like: the indirect diffuse light alone (`TERTIUS_PROBE_VIEW=1`, bloom off), turned back to linear radiance through the tone curve, against the trace's traced indirect light at the same pixels.

| Patch | #223's probes | With the cache | Trace | Trace's first bounce |
|---|---|---|---|---|
| Exit cabin, back wall | 0.0284 | 0.0397 | 0.0346 | 0.0268 |
| Exit cabin, cockpit floor's middle | 0.0139 | 0.0166 | 0.0164 | 0.0135 |
| Exit cabin, near floor | 0.0680 | 0.0776 | 0.0666 | 0.0611 |
| Orbit cabin, floor | 0.0099 | 0.674 | 0.556 | |
| Orbit cabin, back wall | 0.0625 | 1.019 | 0.895 | |
| Orbit cabin, ceiling | 0.353 | 0.997 | 0.930 | |

Our values are means over the stills 8 to 23 of each take. One still is not enough: on the cache's side the orbit cabin's back wall varies with a standard deviation of 14% from still to still (see "Faults").

- The orbit cabin's floor now takes its Earth-lit ceiling's light: 0.67 against the trace's 0.56, where #223 gave 0.01. The settled exposure of the orbit scenes falls from about 1.5 to about −2.0 stops.
- In the exit cabin, the first bounce carries 78%, 83% and 92% of the traced indirect light of the three patches (`tools/pt.cpp`, mode `irr`, 2,048 paths per point). #223's probes, one bounce, already give 6%, 3% and 11% more than that first bounce. The cache adds the later bounces on top: 0.0113, 0.0027 and 0.0096, against the trace's 0.0078, 0.0029 and 0.0055. On the cockpit floor that is the trace's amount. On the back wall it is 1.45 times the trace's, and on the near floor 1.75 times.
- So the back wall comes closer to the trace (0.0051 off, against 0.0062), and so does the cockpit floor's middle (0.0002 off, against 0.0025). The near floor moves past it (0.0110 off, against 0.0014). See "Faults".

## Videos

Each video is at game speed, #223's probes on the left and the probes with the cache on the right, plain, with auto exposure. The scene scripts are #223's. "Change between frames" is the mean luma change between consecutive frames over the whole picture (ffmpeg `signalstats` YDIF, 0 to 255, frames 30 and on).

| Scene | Video | Stops, #223 | Stops, cache | Change between frames, #223 | Change, cache |
|---|---|---|---|---|---|
| Bay sunbeam | `videos/bay-sunbeam.mp4` | −4.63 | −4.67 | 0.70 | 0.70 |
| Rect lamps (orbit) | `videos/rect-lamps.mp4` | 1.53 | −1.95 | 0.88 | 0.70 |
| Exit floor | `videos/exit-floor.mp4` | −2.93 | −2.95 | 0.65 | 0.65 |
| Cockpit | `videos/cockpit.mp4` | 5.67 | 5.62 | 0.43 | 0.41 |
| Cabin lamp switch (orbit) | `videos/lamp-switch.mp4` | 1.54 | −2.08 | 0.84 | 0.67 |
| Shuttle walk (orbit) | `videos/shuttle-walk.mp4` | 1.50 | −2.15 | 0.97 | 0.75 |
| Deck walk | `videos/deck-walk.mp4` | −3.28 | −3.36 | 0.67 | 0.68 |

- No video shows a new blotch, flicker or block at the size of a cell. The orbit scenes change less between frames than with #223's probes.
- The orbit rooms are blue: the Earth's light now reaches every surface after its bounces. On the ceiling, the soft patches of #223 remain, at the probes' own scale.

### The lamp switch

A switch's settle time is the number of frames that the floor's luma takes to reach 90% of its change, at a fixed exposure. #223 measured 30 and 38 frames (lamps off, lamps on) with its own crop and its own exposure. The same measure on the probes' indirect light alone (`TERTIUS_PROBE_VIEW=1`, a fixed exposure):

| Scene | #223's probes | With the cache |
|---|---|---|
| Lamp hall (`lamp-hall-16`, lamps x −15 to −8) | 28, 26 | 28, 30 |
| Orbit cabin (lamps z −12 to 4) | 25, 28 | not measurable |

In the orbit cabin with the cache, the Earth's bounce light outweighs the switched lamps on the floor. The switch changes the floor's indirect light by less than its slow drift of about 2 luma levels over the take. In the lamp hall, the cache adds at most 4 frames.

The cache's own lag shows where the cache carries most of the light. At a fixed exposure, the orbit cabin's floor reaches its level about 80 frames after the cache starts empty. With 32 samples per cell, it still grew after 460 frames (see "Design", item 7).

## Cost

GPU frame span without the capture pass, at 2/3 render scale of 1920 × 1080, 5 interleaved runs of each side (`tools/ab-timing`), main 66d77c604 with `TERTIUS_SCREEN_PROBES=1` against this branch:

| Scene | main (#223's probes) | With the cache | Difference |
|---|---|---|---|
| Exit cabin (`ter-kh4g-cabin-timing.json`) | 7.42 ms | 8.12 ms | +0.70 ms |
| Deck (`temporal-upscale-timing.json`) | 7.83 ms | 8.47 ms | +0.65 ms |

Both stay within 8.6 ms. The deck again after #225, #229 and #226 (#231) reached main, 5 interleaved runs, main 587844701 against this branch with 587844701 merged in: 7.93 ms against 8.55 ms, +0.62 ms. Main itself grew by 0.10 ms, so the deck now stays within 8.6 ms by 0.05 ms. The rays grew by 0.34 ms, the update took 0.306 ms and the sweep 0.017 ms. Each new step, by `--step-timestamps on`, median ms:

| Step | Exit cabin | Deck |
|---|---|---|
| Probe rays, growth (cache reads and their guard rays) | +0.40 | +0.35 |
| Cache sweep | 0.019 | 0.021 |
| Cache update | 0.281 | 0.301 |

The guard rays are most of the rays' growth. A build without them (a test of cost only, which leaks) grew the rays by 0.02 ms. Guard rays that treat cutouts as solid saved nothing.

## Faults

1. The exit cabin's near floor gets 17% more indirect light than the trace, and the back wall 15% more. Part of it comes from #223's first bounce, 11% and 6% above the trace's first bounce there, which the cache carries into the later bounces. The later bounces themselves are 1.75 and 1.45 times the trace's. A likely cause, not tested: a cell gives every point of its surface the anchor's irradiance, so a point in a corner gets the light of a more open place. This is the cell-size blur of the second and later bounces that "What applies", item 3, accepted.
2. A third surface in the same cube that faces the same way, and that sees neither of the two anchors, gets no light from the cache. It keeps its direct light and #223's first bounce. No still or video showed this.
3. A wall or step lower than a quarter of a cell's side does not block a guard ray: 3 cm near the eye, 25 cm for a cell of 1 m at 16 m. Light across such a step is not a leak through a wall.
4. The orbit cabin's lamp switch cannot be measured with the cache, because the Earth's light outweighs the lamps (see "The lamp switch").
5. The orbit cabin's far back wall wanders slowly. Over 16 stills, its indirect light has a standard deviation of 14% with the cache, against 5% with #223's probes. In the fixed-exposure film of the lamp switch, the wall's luma drifts between 116 and 142 over 1 to 2 s, where #223's drifts between 174 and 192. The wall is about 10 m from the eye, so its cells are 1/2 m or 1 m wide and few. Each takes one ray every other frame into a mean of 4, and the probes' filters do not average the noise of so few cells. No video showed it as flicker: the change between frames in the orbit scenes is lower than #223's. More samples for large cells would cut it, at the cost of lag.
6. When more new keys than free cells meet in one bucket of 16 in one dispatch, the GPU's order decides which keys get a cell, so the same frames could then differ. The scenes measured fill a small share of the 262,144 cells.
7. A teleport fades the later bounces in. The cache restarts after a move of more than 1 m, and the cells of a new view start empty. The Host slices' captures measured it, with the warm-up draws of a still raised for the measurement only. The airlock chamber's floor, as a sum of its 8-bit channels, reads 0, 3, 8, 15, 27 and 30 after 2, 9, 17, 33, 65 and 129 frames. The carried crate's top reads 83, 105, 116, 137, 155 and 165 after 2, 9, 17, 33, 65 and 129 frames. So at 60 frames per second, the later bounces reach about half their light in 0.5 s and about 90% in 1.1 to 1.2 s. The Earth-lit hull face beside the floor changed from 64 to 61 in red over the same frames, so the exposure hardly moved. `ScriptCommandExposureTests.AHeadlessFilmUnderAutomaticExposureWritesTheSettledExposureOfTheNewViewForEveryFrameAfterACameraCut` fails on this branch and passes on main: the exposure of the frames after a camera cut drifts by 0.075 and 0.094 stops, over its bound of 0.0625. A cut without a move keeps the cells but clears the probes' buffers. The likely cause of the drift, not tested, is the same rise of the later bounces through the probes.
8. The Host slices' stills show the probes and the cache cold. The still rule (`StillRule.For`) gives a headless still its warm-up draws only under the screen tracer or FSR 3, and `GpuTesting.LikeAScriptedRunOptions` turns both off. So each capture draws 2 frames, where the demo's scripted stills draw 33. #208's path trace (`pt`, 1024 samples) agrees with the settled cache at the two points that it checked: the airlock chamber's floor (1, 4, 16) against the cache's (2, 6, 22) after 129 frames, and the crate's top (14, 64, 73) against (15, 68, 82). The crate's paint is green, so its top is a green blue, and the test's "blue over green by 20" is wrong for the trace too. At 2 frames the floor reads (0, 0, 0) and the top (5, 35, 43). On main 15ccf1208, without the cache, both read (0, 0, 0), and `AirlockSliceTests.FromOutsideEarthShowsBelowTheHull...`, `ThrowSliceTests.ThePersonSeesTheCarriedCratesLitTop...` and `WalkSliceTests.AfterTheQuarterTurnThePortWallFillsTheView` fail there too. A still rule that counts the probes' histories gives the slices 32 warm-up draws. A trial of it passed the floor test, but it changed the exposure of other captures and turned 9 other Host and Rendering tests red, so it is not part of this branch.

## How to reproduce

- The tests: `dotnet test --project tests/Tertius.Rendering.Tests -c Checked --filter-class '*.ScreenProbeRenderTests'` (6 tests). `InsideAGlowingClosedBoxEverySurfaceTakesTheGlowOfAllBouncesAsItsDiffuseLight` needs every bounce. `ALitRoomLeavesTheDarkRoomBehindAThinWallDark` puts a 2 cm wall off the cells' grid between a lit and a dark room. With the guard ray replaced by `true`, the dark room reads 0.19 and the test fails. `TheSameFramesDrawTheSameImageTwiceWithTheCacheOn` draws the same frames in two renderers and needs identical floats. `TheCellsOfARoomThatTheCameraLeftAreFreed` needs the cache empty 70 frames after the camera left a glowing box.
- The stills: the Release demo, headless, with `--script` of #208's `cabin.json` and `orbitcabin.json` (`docs/research/issue-208/tools`), `--exposure -0.004119873` and `--exposure -1.6`, `--in-flight 1`, with `TERTIUS_PROBE_CACHE` at 0 and 1. For the patches, add `TERTIUS_PROBE_VIEW=1 --bloom off`, invert the tone curve as #208's `common.py` `tone()` does, and take the luma means of the patches (in 960 × 540 pixels: back wall 300–600 × 150–250, cockpit floor's middle 350–480 × 290–318, near floor 150–450 × 420–520; orbit floor 300–660 × 380–500, back wall 380–580 × 205–280, ceiling 330–630 × 40–120).
- The trace's bounce split: `pt <dump> 023 irr <points> <out> 2048` on the patches' pixels, every 12th pixel at the dump's 1280 × 720.
- The videos: #223's scene scripts at 1920 × 1080, `--video <file>.mkv --fps 60`, then `ffmpeg -filter_complex hstack=inputs=2 -c:v libx264 -crf 18 -pix_fmt yuv420p`.
- The lamp switch: `TERTIUS_LAMP_SWITCH=160-360` with `TERTIUS_LAMP_SELECT=x:-15:-8` in `lamp-hall-16` (10 ticks, then a film of 460 frames) at `--exposure 4.99`, and `z:-12:4` in the orbit cabin (the person's camera, 60 ticks, then 460 frames).
- The cost: `tools/ab-timing/ab_run.sh`, `--exposure -0.19` for the cabin and `-0.04` for the deck, `--step-timestamps on`.

## Mutation testing

`tools/mutate.py` ran 22 hand-chosen mutants of the changed lines against `ScreenProbeRenderTests`. 14 were killed: one side for every normal, no guard ray, no ticket, the last claim wins in place of the lowest ray, the probes read this frame's parity, the update's half picked by the cell's index, reads that do not keep their cell, every read keeps a cell alive, every update ray keeps cells alive, no 1/π at the hit, no cell updates, radiance in place of irradiance, an anchor that is never set, and no update dispatch. The first run, before the determinism test and the rule of a cell's life, killed 9 of 17. The 8 survivors:

| Mutant | Why no test kills it |
|---|---|
| Slot 0 only | Judgment call. Slot 1 gives a surface its later bounces only in the strip of one cell (1/8 m near the eye) next to a thin wall. The tests' views cannot resolve that strip. No light leaks without it, so the thin-wall test still passes. |
| Probe reads never mark a cell | Judgment call. Then only probe rays keep cells alive, and the cells one bounce behind the view that no probe ray meets are freed. Probe rays meet nearly every surface near the view, so a test needs a surface hidden from every probe ray but seen from a cell, and no test scene has one. |
| Every read makes a cell | Cost only: the update rays also make cells off screen. The light does not change. |
| The guard ray not lifted | Cost only (0.06 ms on the deck). |
| No averaging (1 sample) | Noise only. The tests compare means over frames. |
| An average of 64 samples | Lag only. The lag is measured on the videos and the lamp switch, not in a test. |
| A cell freed one frame after its last read | In the tests' still views, every cell is read in every frame. It matters for a moving camera, where the videos show no fault. |
| The cache restarts after a 1 m move | The reset policy. A restart only loses light for some frames, which no test asks for. |
