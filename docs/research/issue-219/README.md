# Window lights: the Earth's light through the orbit cabin's windows, without noise (#219)

In the orbit cabin, almost all the light is the sunlit Earth, seen through windows. The screen probes of #223 find that light only when one of their rays happens to pass through a window, and a window is smaller than one of a probe's 64 direction cells. So the ceiling shows blotches 50 to 150 px wide that change in every frame. The hash grid cache of #227 brings the light to the floor, but the ceiling's light is a first bounce, and the probe rays must still find it.

This work removes the noise at its cause: no estimate depends on a rare ray through a window.

No Unreal Engine source code was read or used for this work.

## Terms

- A window: an opening in a wall with a glass pane, between the room and what lies outside. In the scenes, every window is a pane of glass, and the ray scene of #223 leaves glass out, so a ray passes through the opening.
- The front of a window: the side that faces the room. Its light goes into the room.
- A window's outside radiance: the light that arrives at the window from outside, by direction. For the orbit cabin that is the Earth and black space. For the exit cabin's cockpit it is mostly the station's sunlit hull, 50 to 110 m away.
- The change between frames: the mean luma change between consecutive frames (ffmpeg `signalstats` YDIF, 0 to 255) over a crop, at a fixed exposure, as #223 measured it.

## Two designs

### Design A: window lights in the direct pass

Each window becomes a light of the direct pass, a rectangle like the rect lights, with LTC and shadows. Its radiance is its outside radiance in each direction, which many rays per window measure, all through the window. Every receiver shares that measurement, so the light on the ceiling is smooth and has no noise per probe. A probe ray that reaches a window counts nothing there, because the light already holds that light, as a lamp's panel that holds its rect light does today.

### Design B: portal sampling in the probes

Each probe sends part of its rays at points on the windows, and combines them with its cosine rays by multiple importance sampling. Every probe then finds every window that it can see, with exact occlusion and the real outside radiance.

### What each costs here

The facts that decide between them:

| Fact | Where it comes from |
|---|---|
| The orbit cabin has 18 windows: 8 in the port wall, 9 in the starboard wall, and one 6 × 2 m in the nose. | `DemoScenes.Windows` |
| The exit cabin (the shuttle in demo-exit) has 21 panes: 5 in the cockpit and 16 in the cabin. The cockpit panes are quads, not rectangles. | `DemoScenes.Shuttle.Glass` |
| A rect light's shadow takes 6 tiles of the shared atlas, one cube face each, because no one cone holds its whole front. The atlas holds 64 tiles. | `ShadowTiles.TilesOf`, ARCHITECTURE.md, "Local shadows" |
| The orbit cabin's 5 ceiling panels and the airlock's lamp already take 36 tiles. | `DemoScenes.CeilingPanelLight` |
| A probe ray's hit and a cache update's hit run the direct pass's light loop. Where no tile holds a light, the hit traces one shadow ray per light. | `ray_hit.glsl`, `rayLightVisibility` |
| The probes trace about 230 thousand rays per frame at 2/3 render scale. With hit lighting they take 1.3 ms. | #223's README, "Cost" |
| The deck has the 21 panes of the parked shuttle in view, and its frame takes about 8.47 ms with #228, against the budget of 8.6 ms. | #227's README, "Cost" |

So design A as stated does not fit:

1. Shadows. The 18 windows of the orbit cabin need 108 tiles, and only 28 are free. Without tiles, a window's light has no shadow at a pixel. Constraint 5 (people and crates shadow the light) fails.
2. The hits. Every probe hit and cache hit would loop over the windows too. Where tiles do not hold a window, each hit traces a shadow ray toward it: up to 18 rays for each of 230 thousand hits.
3. The deck. The shuttle's 21 window lights would join the light list wherever their reach touches the view, and the deck has no time to spare.

Design B fits the cost, because it takes part of the 64 rays that a probe traces now. But a sampled estimate keeps noise in proportion to the share of rays that a probe can give each window. It also needs the cache: the floor takes its light off the window-lit ceiling, through the cache's cells, and each cell traces one ray per two frames. A cell's estimate of the windows would need portal rays of its own. And the cells of a probe's octahedral map are means of the rays inside them, so a portal ray's sample must go into its cell with a weight that keeps both estimates fair.

### The choice: design A's light, gathered where the probes gather

The design built here keeps design A's model of the light and moves the place where it is summed:

- A window is a light. Its outside radiance is measured once per window by rays that start on the window and leave through it: 256 rays per window per frame, one per texel of a map of the outward hemisphere, averaged over the frames. Every receiver shares that map. That is design A's measurement, and it holds the hull of the exit cabin's cockpit as well as the Earth.
- A probe sums each window's light in closed form: the window's solid angle in small patches, each patch's radiance from the map, projected onto the probe's spherical harmonics. That gives the same smooth light as the direct pass would, with no ray that must find the window by chance.
- A probe traces visibility rays toward points on its brightest windows, so a person or a crate between the probe and the window shadows its light. Where nothing blocks the window, the rays all pass, and the light is exact. Only a partial shadow has noise, at the probes' resolution.
- Each cache cell adds the windows' irradiance at its anchor in the same way, with one visibility ray to one window chosen by its light. So the floor takes the ceiling's window light as a bounce.
- A probe ray or a cache ray that meets a window from the room's side counts nothing, because the window's light already holds what lies beyond it. A ray from outside passes through the pane, as before. This is how a lamp's panel holds its rect light now (`glowSent`): a source sends its light once.

Why not per pixel, as design A says: a pixel's own sum would need a shadow for each window at each pixel, and the tiles do not fit (above). The light through a window is a broad, soft light. The probes resolve it at 16 × 16 pixels, as they resolve the same light today, and their resolution is enough for it.

Why not design B: its noise falls, but it does not go away. Each probe would have to find the windows again in every frame, with a share of its rays. With design A's measurement, the probe only checks whether each window is blocked, and an open window gives the same light in every frame.

The cost falls only on the scenes with windows. A probe or a cell behind a window skips it after one test of its side. (Commit 667cba707 said that the deck then has no windows. That is wrong: the eye on the deck stands in front of the 10 windows of the shuttle's far side. "Design" below gives the deck's real cost.) The maps cost 256 rays per window per frame: 5,376 rays for the shuttle's 21 panes, against the probes' 230 thousand.

### The situation check

Portal sampling comes from offline path tracing: Bitterli and others, "Portal-Masked Environment Map Sampling" (EGSR 2015), samples an environment map behind portals for a path tracer that takes hundreds of samples per pixel. Its outside is an environment map at infinity. Ours is geometry at 50 m to 400 km, and a probe has 64 rays. That situation differs from ours on both counts, which is one more reason for design A's shared measurement.

The window light here is no technique from a paper. It is the light model of this engine applied to an opening: a source sends its light once, and the hits of rays do not count it again.

## Status

Paused on 2026-12-11 at a744d6e9c. A window light comes from a pane of glass (`WindowLightData`). An opening without glass, such as an open hatch, a doorway or a gap in a hull, has no window light, so its light still depends on the probe rays that pass through it. The design may change at that root.

What works:

- The light through glass windows is still: the ceiling's slow boil in the orbit cabin falls from 1.265 to 0.638, and its change between frames from 0.583 to 0.522 ("Stillness").
- No light is counted twice: all six patches come closer to the path trace ("Light against the path trace"). The exit cabin's cockpit floor takes 0.0176 against the trace's 0.0164 and #228's 0.0186.
- People and crates shadow the window light (`WindowLightRenderTests`).
- Nothing depends on the side of a window that the eye stands on.
- All 3958 Rendering tests and 44 Host tests pass.

What is not finished:

- The deck takes 8.82 ms, over the budget of 8.6 ms and 0.30 ms over main ("Cost").
- Coverage and mutation testing did not run. A list of 36 mutants of the shaders, the batch, the slots, the ray scene and the scenes is ready but was not run. The official Stryker run of Core and Simulation was stopped before its end.
- The review round did not run.

## Design

ARCHITECTURE.md, "Window lights", describes the built design and its parts. This section gives the pictures, the measurements, the faults that the work found, and how to make them again.

### Pictures and videos

Each picture and video shows main (a8e4dce50) on the left and this branch on the right, at game speed, with no marks. Each side has its own settled exposure where the take sets one.

| File | What it shows |
|---|---|
| `videos/warm-fixed.mp4` | The orbit cabin from the person's place, frames 120 to 360 after the start, each side at its own settled exposure (main −2.39, this branch −2.18 stops). The ceiling's blotches of main are gone. |
| `videos/rect-lamps.mp4` | The orbit cabin from a cold start, frame by frame, at the automatic exposure. |
| `videos/shuttle-walk.mp4` | A walk through the shuttle of the exit scene, past the cockpit's windows. |
| `videos/deck.mp4` | The station's deck from outside the parked shuttle, with all 21 of its windows in the frame. It matches main. |
| `pictures/orbit-cabin.jpg` | The orbit cabin at a fixed exposure of −1.6 stops, frame 23. |
| `pictures/exit-cabin.jpg` | The exit cabin at a fixed exposure of 0 stops, frame 23. |
| `pictures/deck.jpg` | Frame 100 of the deck video. |

### Stillness

The change between frames (see "Terms") on the ceiling, a crop of 1200 × 300 px at the top of `warm-fixed`, from frame 30. The slow boil is the spread over time of the mean of each block of 48 × 48 px, after the frame's mean level is taken out, from frame 90 (`scripts/boil.py`, "local").

| Measure | main | This branch |
|---|---|---|
| Change between frames (YDIF) | 0.583 | 0.522 |
| Slow boil, local | 1.265 | 0.638 |

### Light against the path trace

The indirect light of six patches, in W/(m² sr), the mean of frames 8 to 23 with the probes' light alone (`TERTIUS_PROBE_VIEW=1`, no bloom), from the PNGs through the inverse of the tone curve (`scripts/patches.py`). The trace column is #227's (`tools/pt.cpp`, mode `irr`, 2,048 paths per point).

| Patch | main | This branch | Trace |
|---|---|---|---|
| Orbit cabin, ceiling | 1.092 ± 0.029 | 0.931 ± 0.012 | 0.930 |
| Orbit cabin, floor | 0.750 ± 0.020 | 0.625 ± 0.007 | 0.556 |
| Orbit cabin, back wall | 1.058 ± 0.091 | 0.936 ± 0.023 | 0.895 |
| Exit cabin, back wall | 0.0443 ± 0.0022 | 0.0412 ± 0.0003 | 0.0346 |
| Exit cabin, cockpit floor's middle | 0.0186 ± 0.0016 | 0.0176 ± 0.0002 | 0.0164 |
| Exit cabin, near floor | 0.0961 ± 0.0004 | 0.0668 ± 0.0008 | 0.0666 |

Every patch comes closer to the trace, so the window's light is not counted twice. The ± is the spread over the 16 frames: on this branch it falls by 2 to 13 times.

### Cost

GPU frame span on aleph (RX 9060 XT, RADV) at 2/3 render scale, 1920 × 1080, median of 3 interleaved runs per tree (`tools/ab-timing/ab_run.sh`).

| Scene | main | This branch | Added | Parts of the added time |
|---|---|---|---|---|
| Exit cabin | 8.269 | 8.497 | +0.228 | shares 0.144, cache update 0.110, harmonics 0.024 |
| Orbit cabin | 4.830 | 4.956 | +0.126 | shares 0.041, cache update 0.038, harmonics 0.021, rays with the maps beside them 0.018 |
| Deck | 8.516 | 8.816 | +0.299 | shares 0.101, cache update 0.098, rays with the maps beside them 0.064, harmonics 0.012 |

The cabins were measured on 19167b27f and the deck on a744d6e9c, which only makes the cache update cheaper. The exit cabin keeps under the budget of 8.6 ms. The deck does not: main takes 8.52 ms there, and this branch 8.82 ms. On the deck the eye stands outside the shuttle, and most probes and cells expect less than 2% of their light from its 21 windows. They trace 1 window ray instead of 8, but the shares pass still finds each probe's expected light in a loop over all the windows that it faces.

### Faults found on the way

- The map read at the patch's center took one texel for a patch that covers many. As a probe moved, its patches' centers crossed the texels of a detailed outside, and the exit cabin's panels beside the cockpit mottled. A patch now reads the mip level whose texel covers as much solid angle as the patch (06ba6f6ba).
- With the quad in the middle of the wall, the room took 7% more light than the rays through the opening found, because the map averages the shadow of the opening's outer half over the whole window. The quad now lies in the outer face of the opening.
- A ray query in the harmonics shader lowered its occupancy: the pass took 0.42 ms instead of 0.04 ms. The visibility rays moved to a pass of their own, "window shares" (2cd282adf).
- On RADV a wave that traces takes about as long with 8 rays as with 18. One workgroup per probe cost 0.33 ms in the exit cabin. Eight probes per workgroup of 64 lanes cost 0.14 ms.
- Commit 667cba707 left out a window that the eye stands behind. Its message said that the deck then has no windows. That was wrong: the eye on the deck stands in front of the 10 windows of the shuttle's far side. The rule also lost the light of a cabin seen from outside through the near panes. Commit e1a1d8dfa removed it, and nothing in the design depends on the eye's side of a window.
- After the merge of #234, a cut's warm-up replaced each cell's light with one update. A quiet cell's window light then came as 0 or as 8 times its share, so a few cells flashed in the frame of the cut. A warm-up update now traces every cell's window ray.

### How to reproduce

The takes run the Release demo headless under the GPU lock, with the scripts in `docs/research/issue-219/scripts/`:

```
bash tools/gpu-lock.sh --shared <log> dotnet src/Tertius.Demo/bin/Release/net11.0/Tertius.Demo.dll --script <script> --headless --out <dir> [arguments]
```

| Take | Script | Arguments |
|---|---|---|
| warm-fixed | `rect-lamps-warm.json` | `--exposure <the settled stops of a take without --exposure> --video <dir>/w.mkv --fps 60` |
| rect-lamps | `rect-lamps.json` | `--video <dir>/r.mkv --fps 60` |
| shuttle-walk | `shuttle-walk.json` | `--video <dir>/s.mkv --fps 60` |
| deck | `cnt-deck.json` | `--size 1920x1080 --exposure -0.04 --video <dir>/d.mkv --fps 60` |
| orbit patches | `orbitcabin.json` | `--exposure -1.6 --in-flight 1 --bloom off`, with `TERTIUS_PROBE_VIEW=1` |
| exit patches | `cabin.json` | `--exposure -0.004119873 --in-flight 1 --bloom off`, with `TERTIUS_PROBE_VIEW=1` |

The change between frames: `ffmpeg -i w.mkv -vf "crop=1200:300:360:0,signalstats,metadata=print:key=lavfi.signalstats.YDIF:file=-" -f null -`, mean from frame 30. The boil: `python3 scripts/boil.py w.mkv 1200:300:360:0`. The patches: `python3 scripts/patches.py -1.6 orbit main=<dir>/orbitcabin mine=<dir>/orbitcabin`, and `-0.004119873 cabin` for the exit cabin. The timing: `tools/ab-timing/ab_run.sh` with `DEMO_ARGS="--size 1920x1080 --video none --step-timestamps on --exposure <stops>"` and the scripts `scripts/temporal-upscale-timing.json` (deck, −0.04), `scripts/ter-kh4g-cabin-timing.json` (exit cabin, −0.19) and `scripts/ter-kh4g-rect-lamps-timing.json` (orbit cabin, −2.3).

## Best case of guiding

Branch `issue-219-aim-best-case`, from 5468a156e. This experiment asks how much of the window lights' gain a learned guide could give at best. Here the windows' table serves only as an oracle of where the windows are, not as a light (`ResearchAim`):

- `TERTIUS_WINDOW_LIGHTS=0` turns the window lights off. The panes leave the ray scene, so a ray through a window reads the Earth beyond it, as on main, and no pass gathers a window's light.
- `TERTIUS_AIM_PROBES=<percent>` aims that share of each probe's 64 rays at uniform points on the windows that it faces, each window by its projected solid angle. The other rays spread evenly over the 16 blocks of 2 × 2 cells, the same count in each, in place of main's steered rays. Each block's light is the balance-heuristic estimate over every ray that ends in it, so the cells' means stay fair.
- `TERTIUS_AIM_CACHE=<percent>` aims each cache ray at a window with that chance, else it takes the cosine ray of main. The balance heuristic weights both kinds.

The measures are those of "Stillness" and "Light against the path trace", on the same ceiling crop. Every take without the window lights has main's settled exposure, −2.39 stops. The window lights have their own, −2.18 stops (taken on 19167b27f).

| Variant | Change between frames (YDIF) | Slow boil, local | Ceiling patch (trace 0.930) |
|---|---|---|---|
| main a8e4dce50 | 0.583 | 1.265 | 1.092 ± 0.029 |
| Window lights off, no aim (control) | 0.583 | 1.265 | 1.092 ± 0.029 |
| Window lights | 0.522 | 0.638 | 0.931 ± 0.012 |
| Aim in probes, 50% | 0.531 | 0.901 | 1.038 ± 0.041 |
| Aim in cache, 50% | 0.585 | 1.248 | 1.080 ± 0.017 |
| Aim in both, 50% | 0.532 | 0.813 | 1.026 ± 0.019 |
| Aim in both, 75% | 0.598 | 1.607 | 1.034 ± 0.044 |

- The control gives main's numbers exactly, so the switch changes nothing else.
- With perfect aim in both at 50%, the slow boil falls from 1.265 to 0.813. That closes 72% of the way to the window lights' 0.638. The change between frames comes within 0.01 of the window lights.
- The probes matter more: their aim alone takes the boil to 0.901, and the cache's aim alone to 1.248.
- At 75%, only one uniform ray stays in each block, and the light of the lamps and the bounces gets noisier than the aim gains. The boil rises to 1.607, above main.
- With the probes aimed, the ceiling reads about 5% under main. That is no weighting fault: the same uniform blocks with no aimed ray (`TERTIUS_AIM_PROBES=1`, which rounds to 0 aimed rays) read 1.039, the same as the aimed 1.038. The 5% comes from giving up main's steered rays. The window lights and the trace read 0.93, so main's steered estimate may stand high, but this experiment does not show why.
- The cost was not measured. A learned guide would cost differently.

Video: `videos/aim-best-case.mp4`, at game speed: main on the left, the window lights in the middle, and aim in both at 50% on the right. Each side shows the ceiling at its fixed exposure, frames 120 to 360 after the start.

To make the takes again, set the switches before `--script rect-lamps-warm.json --exposure -2.389354` and before the patch take of "How to reproduce", for example `TERTIUS_WINDOW_LIGHTS=0 TERTIUS_AIM_PROBES=50 TERTIUS_AIM_CACHE=50`.
