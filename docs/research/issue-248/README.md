# Issue #248: the orbit cabin's diffuse light against the path trace

Issue #248 found that with the hash grid cache on, the screen probes' diffuse light on the orbit cabin's ceiling read
5.1 % over the path trace, and on its floor 7.9 % over. This record finds where each part of that gap comes from. It
also measures what the probe rays' texture cone costs and gives.

All measurements are on aleph (RX 9060 XT, RADV), at the headless demo's default render scale of 2/3. The engine runs
on main `661ae5f06` for items 1 to 3, on main `874dc2a0d` for the initial cone trade, and on main `a1192ad30` (after
#403 fixed moved-hit diffuse history boil) for the final re-test and decision. The tracer is `tools/pathtrace/pt.cpp`
with `MostSegments = 64` (`BO = 64`) and this record's switches (`tools/README.md`, "Build and run the tracer").

Terms:

- E/π: the irradiance on a surface over π, in W/(m² sr). A white surface lit by E shows E/π.
- First bounce: light whose path meets one surface before the patch.
- Point read: a texture read of the nearest texel at the hit, as a camera pixel reads it.
- Cone read: a texture read at the mip level of a cone across the hit's distance, trilinear, as a probe ray's hit
  reads it (`hitTexture` in `ray_hit.glsl`). The probes' trace rays use a cone of 0.443 rad (`CellSpread` in
  `screen_probe_trace.comp`), and the cache's rays use 0.8 rad (`CacheRaySpread` in `screen_probe_cache.comp`).
- pt's CONE mode: the tracer with `CONE=0.443 CONE_LATER=0.8`, whose hits read textures as the engine's rays do.
- Band-limited first bounce: the first bounce with each direction weighed by the cosine's spherical harmonic bands 0
  to 2, not by the cosine. It is the most that the probes' L2 harmonics can hold. pt gives it in field 13 of mode `irr`.

The orbit cabin takes 98 % of its diffuse light from the sunlit Earth through its windows. Its Earth in the test scene
is `EarthGrid`: 1024 × 512 sRGB texels of deep blue (35, 85, 170) with pale lines (190, 210, 240) 0.7° wide every
10°. The lines cover 13.6 % of the map.

The patches are the ones of #248: the ceiling at pixels (440, 53) to (840, 160) and the floor at (400, 507) to
(880, 667) of 1280 × 720. The tracer starts at 700 ceiling points and 560 floor points, the surfaces that the camera
rays meet in the dumped frame 23.

## Item 1: the Earth's hits read 7 % over

The probe rays that met the Earth carried 7 % more light than the trace's rays. The cause is the cone read, and both
reads are right for what they model.

### Which texture read the trace makes

The first bounce on the ceiling, by how the trace reads the Earth's map, 1024 paths per point:

| The trace reads | First bounce E/π | Against the dump's copy |
|---|---|---|
| The dump's copy, 512 × 256, nearest texel | 0.532 | 1.000 |
| The exact map, 1024 × 512 (the engine's level 0), nearest texel | 0.529 | 0.995 ± 0.009 |
| The exact map at 4096 × 2048, nearest texel | 0.520 | 0.978 ± 0.009 |
| The exact map at 1024 × 512, by a cone of 0.443 rad | 0.584 | 1.097 ± 0.012 |

The size of the copy changes the first bounce by 2 % at most. The cone read adds 10 %. The floor sees no Earth
directly, so its first bounce is the same in every row.

### Why the cone reads more light

A cone read averages the map over the cone's footprint at the Earth, a few hundred km. The windows show a part of the
Earth where the pale lines are near, so the average takes in more line than the ceiling sees by point reads. Where
the lines fall decides the sign. With the grid moved by a fraction of its 10° spacing, the cone's first bounce over the
point read's first bounce is:

| Grid offset | Cone over point, first bounce |
|---|---|
| 0° | +11.0 % |
| 2.5° | −6.9 % |
| 5° | −2.3 % |
| 7.5° | −0.3 % |
| Mean | +0.4 % |

So the cone does not add light on average. It blurs the map, and over this one view the blur adds light. Neither read
is wrong: the point read is the map, and the cone read is the band-limited filter that the probe rays use on purpose,
to keep fine texture out of the probes' few rays.

### All bounces and per-bounce breakdown

The trace with paths of up to 64 surfaces (`BO = 64`), 1024 paths per point (4096 paths per point for the band-limited
first bounce), against the engine with the cache on:

| Patch and trace mode | Bounce 1 | Band-limited bounce 1 | Bounce 2 | Bounces 3 to 64 | All bounces (`BO = 64`) |
|---|---|---|---|---|---|
| Ceiling, pt point reads | 0.526 | 0.489 | 0.012 | 0.805 | 1.343 ± 0.015 |
| Ceiling, pt cone on first hit (`CONE=0.443`) | 0.583 | 0.547 | 0.012 | 0.805 | 1.400 ± 0.014 |
| Ceiling, pt CONE mode (`0.443 / 0.8`) | 0.583 | 0.547 | 0.012 | 0.869 | 1.465 ± 0.012 |
| Floor, pt point reads | 0.001 | 0.000 | 0.267 | 0.603 | 0.871 ± 0.013 |
| Floor, pt cone on first hit (`CONE=0.443`) | 0.001 | 0.000 | 0.267 | 0.603 | 0.871 ± 0.013 |
| Floor, pt CONE mode (`0.443 / 0.8`) | 0.001 | 0.000 | 0.326 | 0.634 | 0.960 ± 0.010 |

Engine readings on `661ae5f06` against `pt` (`BO = 64`):

| Patch | pt point reads | pt CONE mode (`0.443 / 0.8`) | Engine, cache on | Engine / CONE mode |
|---|---|---|---|---|
| Ceiling | 1.343 ± 0.015 | 1.465 ± 0.012 | 1.418 ± 0.001 | 0.968 |
| Floor | 0.871 ± 0.013 | 0.960 ± 0.010 | 0.932 ± 0.001 | 0.971 |

The cache's cone of 0.8 rad adds 8 % to the later bounces on the ceiling and 10 % on the floor. Against pt's CONE mode,
the engine reads 3 % under. The band limit of the L2 harmonics takes 7 % of the first bounce (item 2), so a small
shortfall against the unfiltered trace matches the model.

The engine with every cone set to 0 (point reads, `CellSpread = 0` and `CacheRaySpread = 0`) reads 1.304 on the
ceiling and 0.839 on the floor with the cache on, and 0.487 with it off. Against pt's point reads that is 0.971 and
0.964.

#248's first criterion compares the engine with pt's CONE mode, because the cone stays (see "Decision").

## Item 2: the first bounce with the cache off

The engine's first bounce on the ceiling is 0.536 ± 0.000. pt's CONE mode gives 0.5887 at 4096 paths per point, and
its band-limited first bounce is 0.5465. The engine reads 0.981 of the band-limited first bounce. The band limit's
share is 0.928 with cone reads and 0.928 with point reads.

At the 163 ceiling probes' own places and normals, pt's band-limited first bounce is 0.535, and the probes' harmonics
read 0.543 ± 0.012.

#248's triage measured 0.495 in the pixels. That number came with `TERTIUS_PROBE_FILTER_PASSES=0`, which also sets
the harmonics' gather reach to 0 tiles. Each probe then fits its harmonics to its own 64 rays alone, and the light
of a pixel varies 117 % from frame to frame (median), against 39 % at the default reach of 2. Over 100 frames at
reach 0, the stages read:

| Reach | Harmonics at each probe's normal | Pixels before the temporal filter | History after it |
|---|---|---|---|
| 0 | 0.530 ± 0.007 | 0.533 ± 0.007 | 0.497 ± 0.001 |
| 2 (default) | 0.531 ± 0.006 | 0.531 ± 0.006 | 0.536 ± 0.001 |

At reach 0 the temporal filter loses 7 %. Its rise limit and its box cut clip the bright frames of that noise more
than the dark ones. Without the rise limit the ceiling reads 0.539, and without the box cut 0.540. At the default
reach neither changes the level (0.536). This is the box's trade against sparkle, not a fault.

The issue's item 2 now reads "within 3 % of the trace's band-limited first bounce", and 0.981 meets it.

## Item 3: steering and the guide

The ceiling's first bounce in the history, cache off, by ray plan:

| Ray plan | E/π |
|---|---|
| Default (steering and guide) | 0.5361 |
| Uniform rays | 0.5363 |
| Steering alone | 0.5361 |
| Guide alone | 0.5367 |

The plans agree within 0.1 %. Steering and the guide lift nothing. The 8 % of the triage came from the reach-0
setting of item 2.

## The cone trade

The rule for the trade: point reads replace the cone only if they cost nothing that anyone could see, and at most
+0.01 ms. Otherwise the cone stays, and #248's first criterion compares the engine with pt's CONE mode.

Two builds of main `874dc2a0d` with the research seed switch (`patches/noise-seed.patch`):

- Main: both cones as they are (`CellSpread = 0.443`, `CacheRaySpread = 0.8`).
- Point: both cones 0, so every probe and cache hit reads level 0 (`patches/point-reads.patch`).

Each build filmed three scenes at the noise seed offsets 0, 37, 101, 211 and 503, with auto exposure: the deck and
the exit cabin (#256's scripts, 120 frames each), and the Blue Danube cut from the orbit through pen-release and fetch
(`scripts/bd-orbit.json`, 601 frames after 20837 ticks of preroll).

Boil is each pixel's display luma, blurred by a Gaussian of 3 px, against its centered running mean over 61 frames,
as a mean absolute difference in display levels (0 to 255). Grain is the same without the blur. `scripts/boil.py`
measures both. Each number is the mean over the five seeds. The seeds agree within 3 % in every row.

| Film | Boil, main | Boil, point | Point against main | Grain, main | Grain, point |
|---|---|---|---|---|---|
| Deck | 0.216 | 0.224 | +4 % | 0.612 | 0.608 |
| Exit cabin | 0.688 | 0.785 | +14 % | 1.002 | 1.097 |
| Pen-release | 2.935 | 1.846 | −37 % | 3.196 | 2.098 |
| Fetch | 4.198 | 2.634 | −37 % | 4.622 | 3.035 |

The orbit film has 60 frames, too few for the 61-frame mean. With a 59-frame mean, both builds boil 10.92.

The auto exposure settles at the same stops in every seed, so the light of the scene differs:

| Scene | Stops, main | Stops, point | Point's light against main's |
|---|---|---|---|
| Deck | −3.688 | −3.472 | −14 % |
| Exit cabin | +0.329 | +1.114 | −42 % |
| Orbit cut | −8.001 | −8.001 | 0 % |

### What the films show

| File | What it shows |
|---|---|
| `media/deck-deck-s0.mp4` | The deck, main left and point right, seed 0, at game speed |
| `media/exit-cabin-cabin-s0.mp4` | The exit cabin, the same way |
| `media/bd-orbit-pen-release-s0.mp4` | Pen-release, the same way |
| `media/bd-orbit-fetch-s0.mp4` | Fetch, the same way |
| `media/boilmap-*.jpg` | A frame of each build above, and each pixel's boil below, on one scale |
| `media/strip-pen.jpg` | The pen-release cabin's Earth-lit wall in frames 170 to 180, main above and point below |
| `media/strip-exit.jpg` | The exit cabin's floor in frames 60 to 70, main above and point below |

- On the deck, the two builds look the same. The boil sits at the edges of the bright windows in both.
- In the exit cabin, point reads darken the scene's light by 0.79 stops, and the floor right of the yellow line
  mottles more.
- In pen-release and fetch, the wall that the Earth lights shows bright cloud-like blotches that come and go with the
  cone. With point reads they are much weaker.

### Which cone makes the orbit cut's blotches

Two more builds keep one cone each, seeds 0 and 37:

| Build | Pen-release boil | Fetch boil |
|---|---|---|
| Main (both cones) | 2.880 | 4.244 |
| Trace rays' cone alone (`CacheRaySpread = 0`) | 2.930 | 4.302 |
| Cache rays' cone alone (`CellSpread = 0`) | 1.848 | 2.740 |
| Point (no cone) | 1.838 | 2.653 |

The blotches come from the trace rays' cone of 0.443 rad. The cache's cone adds none.

### Why the exit cabin's light differs

Only the texture reads use the cones (`hitTexture` in `ray_hit.glsl`, for the base color and the metallic-roughness
maps).

pt on a dump of the exit cabin's frame 60, 1032 points on a grid of 30 px, 256 paths per point:

| pt reads | All bounces E/π | First bounce E/π |
|---|---|---|
| Point | 1.783 ± 0.020 | 1.637 |
| CONE mode | 2.948 ± 0.029 | 2.665 |

CONE mode gives 1.65 times the light of point reads. The engine's exposures give 2^0.785 = 1.72. pt builds its own
linear mip chain, so the engine's mips are not the cause. The cone's choice of level is.

With the cone on the base color of one texture slot at a time (a scratch switch of pt), one map carries +0.83 of the
first bounce's +1.03. That map is a texture atlas (`media/exit-atlas-slot20.jpg`): large pale panels beside a dark
truss column. The cabin's dark frames use the truss. A probe ray's cone of 0.443 rad, a few meters long, picks a level
whose texels span the whole atlas, so the dark frame reads the atlas's light gray. A 336 × 173 map adds most of the
rest.

The metallic maps lose their metal at coarse levels in the same way (`scripts/mrmips.py`). In the station's "Gallery
finishes", the places that are metal at level 0 read metallic 1.00 at level 0 and 0.10 at level 6. But a build that
reads the metallic-roughness map at level 0 and the base color by the cone settles at +0.327 stops in the exit cabin,
the same as main. So the base color makes the gap.

The orbit cabin of item 1 is the mild case of the same mechanism: its Earth has no atlas, and the cone's +10 % there
depends on where the grid lines fall.

## Re-test after #403 (main a1192ad30)

Issue #403 (PR #405, merged at `a1192ad30`) fixed diffuse history boil on moved hits. We re-measured three builds on top
of `a1192ad30` to test if point reads stay clean without moved-hit boil:

- `main`: both cones kept (`CellSpread = 0.443`, `CacheRaySpread = 0.8`).
- `point`: pure point reads (`0.0 / 0.0` on probe, cache, forward light, and reflection rays).
- `point-p0c8`: point reads on probe, forward light, and reflection rays (`0.0`), with the cache's `0.8` rad cone kept.

### Orbit cabin E/π on a1192ad30

Each build ran 560 frozen frames of `orbit-long.json` (frames 40 to 559, 13 blocks of 40 frames, −1.6 stops, bloom off,
`--in-flight 1`). For `main`, we took `TERTIUS_PROBE_VIEW=1` and divided by the measured diffuse albedo
(`[0.8002, 0.8007, 0.8241]` on the ceiling and `[0.8015, 0.8010, 0.8241]` on the floor). For `point` and `point-p0c8`,
we read `E/π` directly with `TERTIUS_PROBE_VIEW=4`.

| Build or trace | Ceiling cache on | Floor cache on | Ceiling cache off | Floor cache off | Ceiling vs pt point | Floor vs pt point |
|---|---|---|---|---|---|---|
| `pt` point (`BO = 64`) | 1.343 ± 0.015 | 0.871 ± 0.013 | 0.527 (0.489 band-limited) | 0.001 | 1.000 | 1.000 |
| `pt` CONE (`0.443 / 0.8`, `BO = 64`) | 1.465 ± 0.012 | 0.960 ± 0.010 | 0.589 (0.547 band-limited) | 0.001 | +9.1 % | +10.2 % |
| `main` (`0.443 / 0.8`) | 1.4198 ± 0.0019 | 0.9324 ± 0.0013 | 0.5363 ± 0.0003 | 0.0123 | +5.7 % (0.969 vs CONE) | +7.0 % (0.971 vs CONE) |
| `point` (`0.0 / 0.0`) | 1.3013 ± 0.0017 | 0.8380 ± 0.0009 | 0.4853 ± 0.0002 (0.4850 uniform) | 0.0099 | −3.1 % | −3.8 % |
| `point-p0c8` (`0.0 / 0.8`) | 1.3679 ± 0.0022 | 0.9329 ± 0.0014 | 0.4853 ± 0.0002 | 0.0099 | +1.9 % | +7.1 % |

### Boil and yellow-baffle trade on a1192ad30

Each build rendered 120-frame films at 1920 × 1080 with auto exposure, and the `pictures/*.png` heatmaps use that same
1920 × 1080 output frame. Boil is each pixel's display luma, blurred by a 3 px Gaussian, against its 61-frame centered
running mean, in display levels from 0 to 255.

| Scene and region | `main` (`0.443 / 0.8`) | `point` (`0.0 / 0.0`) | `point-p0c8` (`0.0 / 0.8`) |
|---|---|---|---|
| `exit-cabin` whole frame (seeds 0, 37, 101; 3-seed mean) | 0.1323 / 0.1340 / 0.1546 (mean 0.1403) | 0.1654 / 0.1676 / 0.1663 (mean 0.1664, +18.6 %) | 0.1691 / 0.1793 / 0.2025 (mean 0.1836, +30.9 %) |
| `exit-cabin` far end wall (`x=570..1180, y=280..580`, 3-seed mean) | 0.264 | 0.260 | 0.285 |
| `exit-cabin` left-railing floor hot spot (`x=600..700, y=800..900`, seed 0 / 3-seed mean) | 0.301 (max 0.58) / 0.185 (max 0.40) | 1.256 (max 3.41) / 0.553 (max 1.30) | 1.164 (max 3.41) / 0.621 (max 1.62) |
| `exit-cabin` baffle yellow flash (`y = 0.5*(R+G)-B > 40` on `470..670, 200..360`) | 0 pixels (max 17.5 / 20.5 / 17.5) | 0 pixels (max 21.0 / 21.5 / 20.5) | 0 pixels (max 26.0 / 21.5 / 21.0) |
| `orbit-cabin` whole frame (seed 0; p99.5) | 0.2868 (p99.5 2.989) | 0.5099 (+77.8 %, p99.5 5.635) | 0.3650 (+27.3 %, p99.5 3.292) |
| `deck` whole frame (seed 0; p99.5) | 0.1122 (p99.5 1.003) | 0.1275 (+13.7 %, p99.5 1.024) | 0.1280 (+14.1 %, p99.5 1.051) |

The inspected side-by-side boil heatmaps (shared scale, `main` on the left and the candidate on the right):

| File | What it shows |
|---|---|
| `pictures/boilmap-exit-s0.png` | `exit-cabin` seed 0: `main` left against `point` right, showing the left-railing floor hot spot |
| `pictures/boilmap-orbit-s0.png` | `orbit-cabin` seed 0: `main` left against `point` right, showing ceiling and wall blotches from `EarthGrid` lines |
| `pictures/boilmap-orbit-p0c8-s0.png` | `orbit-cabin` seed 0: `main` left against `point-p0c8` right, still showing ceiling and wall boil |

#403 removed the far-wall boil and the yellow baffle flash on all three builds. Even after #403, pure point reads still
make visible ceiling and wall blotches on `orbit-cabin` (+77.8 % boil from `EarthGrid`'s 0.7° grid lines). They also
leave a 4.2x floor hot spot next to the left railing in `exit-cabin` (3.0x over three seeds). `point-p0c8` keeps the
floor hot spot (3.9x on seed 0, 3.4x over three seeds). It still raises `orbit-cabin` boil by 27.3 %, and it pushes the
orbit floor `E/π` back to +7.1 % over point `pt`.

## Decision

We keep `main`'s cone reads (`CellSpread = 0.443`, `CacheRaySpread = 0.8`), land #248's three preventative measures, and
close #248:

1. `TERTIUS_PROBE_VIEW=4` in `src/Tertius.Rendering/Shaders/composite_pass.glsl` (documented in `ARCHITECTURE.md` and
   checked in `ProbeLevelRenderTests`) outputs `E/π` directly without multiplying by surface diffuse color.
2. `tools/pathtrace/pt.cpp` defaults to `MostSegments = 64` (`BO = 64`) and adds `CONE`, `CONE_LATER`, `TEXTURE_FILE`,
   and the band-limited first-bounce fields 13 and 14 (checked in `ProbeLevelRenderTests.PathTrace.cs` and
   `SceneDumpRenderTests.cs`).
3. This research record stores the complete per-bounce `E/π` tables, the post-#403 boil trade table, and the three
   inspected heatmaps in `pictures/`.

## Scripts and patches

| File | What it does |
|---|---|
| `scripts/rays.py` | Writes pt's input rays for the ceiling and floor patches from a dumped frame's camera and distances |
| `scripts/grid.py` | Writes the `EarthGrid` map at any size and longitude offset as raw RGBA8, for `TEXTURE_FILE` |
| `scripts/first.sh`, `scripts/first.py` | Item 1: the first bounce by texture read |
| `scripts/second.sh`, `scripts/second.py` | Item 1: all bounces with 64 surfaces, by cone, and the grid offsets |
| `scripts/bl.sh`, `scripts/bl.py` | Item 2: the band-limited first bounce |
| `scripts/stages.py` | Items 2 and 3: the harmonics, the pixels and the history at the ceiling probes |
| `scripts/noise.py` | Item 2: the pixels' noise from frame to frame |
| `scripts/demod.py` | The probe view's E/π on the patches, divided by the surface's color |
| `scripts/boil.py` | The cone trade: level, boil and grain of each film |
| `scripts/cone-takes.sh`, `scripts/bd-orbit.json` | The cone trade's films |
| `patches/noise-seed.patch` | A research switch `TERTIUS_NOISE_SEED` for `RendererOptions.NoiseSeed` |
| `patches/probe-dump.patch` | A research scene dump of the probes' records, harmonics, cells and pixel light |
| `patches/point-reads.patch` | The point-read build: `CellSpread` and `CacheRaySpread` set to 0 |

The scripts hold the scratch paths of the run (`/tmp/claude-1000/r248`). They are a record, not a tool.
