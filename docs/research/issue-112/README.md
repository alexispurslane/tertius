# Rough reflections from the environment map (#112)

The engine takes the reflection that no ray gives from the environment, times the local reflection share (ARCHITECTURE.md,
"The local reflection"). `final/` holds the record of that form. "The prototype" below holds the choice among three
states of a research switch, which no longer exists.

## The final form

The base is 6b9fb850b of #198. The new build is b6cfb00ea. Both films hold one exposure. On
51870adeb, after the next merge of #198, both films and the stills of the deck, the exit cabin, the orbit cabin, the walk's
frame 30 and the row are the same in every pixel.

### The steps in the films

A step is the change of a tile's mean level (0 to 255) from one frame to the next, less the mean change of the frames
before and after it. A frame has 32 × 18 tiles.

| Film | New steps more than 3 levels above the base's | Base steps more than 3 levels above the new ones | Largest step, base | Largest step, new |
|---|---|---|---|---|
| Walk | 87 | 196 | 164.0 | 168.5 |
| Hand-off | 63 | 298 | 137.5 | 137.5 |

The prototype stepped in two frames of the walk, because a rough surface took a redrawn face of the map at once. The eased
levels remove both steps:

| Frames | Largest step beyond the base's, prototype | The same, new | Largest step, base | Largest step, new |
|---|---|---|---|---|
| 85 to 86 | 35.5 | 3.5 | 9.0 | 9.5 |
| 105 to 106 | 28.5 | 2.5 | 26.5 | 25.5 |

### The step of a fresh face (#45)

Three readouts of the walk show the indirect diffuse and specular light apart: with the eased levels, with every level at
once, and with every face of every map drawn in each frame, so that no face is older than the frame. A step is here a share of
the patch's indirect light. `final/pictures/walk-at-once-left-eased-right.mp4` shows the first two states.

| Patch | Frames | Largest specular step, at once | The same, eased | The same, every face | Largest diffuse step, eased |
|---|---|---|---|---|---|
| The side of the lamp housing, at the upper left | 76 to 90 | 47.1% | 3.0% | 8.1% | 4.5% |
| The person's back, in the middle | 78 to 110 | 30.7% | 0.6% | 2.4% | 28.2% |

So a fresh face gave the reflection a step of one frame, and the eased levels remove it. The price is age: the housing leaves
the picture before its reflection gets bright. From roughness 0.5 on, 430 of 274,525 steps of tiles are more than 5 points larger
than with every face, where every level at once gave 1,709.

Below roughness 0.4 a reflection ray gives the reflection, and the levels that a ray's miss reads do not ease. There the two states
hardly differ: 17 and 20 of 5,046 steps are more than 5 points larger than with every face. At the largest of them the
diffuse light steps as much. So this walk shows no step of a fresh face on those surfaces. `final/tables/capture-steps.txt`
holds the numbers.

### The row: where the brown went

The strips of roughness 0.3 to 0.5 lost the brown wall because the map's box was not the room. The box enclosed the bounding
spheres of the meshes: 19.8 × 18.4 × 19.8 m around a room of 8 × 3.2 × 8 m. At roughness 0.3 the lookup then pointed 9°
too high, at the dark upper wall. The map's box now encloses the boxes of the meshes. The share plays no part there: it
is 1.

`final/tables/row-levels.txt` holds the strips. At roughness 0.5 the level is 96, where rays give 87 and the base gave 120.
The ratio of red to blue is 1.51, where rays give 2.11 and the base gave 1.54. The map's lobe at the eye also takes in the
white floor. So the ray limit stays at 0.5.

### The glossy lobes

Only their transmission has readers: the tracer's miss (`volumeTransmissionAt`) and the sharp part of a reflection that no
trace replaces. So the filter and the buffers hold no color for them. The volume's buffer shrinks from 65,927,456 to
64,485,536 bytes, and the light volume pass takes at most 0.007 ms less. The targets of the eased levels add 65,280 bytes per map and 1,008 bytes.

### The GPU time

The median of six runs on aleph's RX 9060 XT, at 1920 × 1080 and 2/3 render scale, in ms. On
the deck and in the crowd the change of the frame stays within the noise. In the exit cabin the runs of the two builds
overlap by only 0.003 ms, and the leaving light pass explains most of the change, so the cost is real. The deck ran on the build before the merge of 6b9fb850b, against 7c382adb3.

| Scene | Frame, base | Frame, new | Leaving light | Light volume | Prefilter |
|---|---|---|---|---|---|
| Deck | 6.957 | 6.975 (+0.018) | +0.031 | −0.006 | +0.005 |
| Exit cabin | 8.266 | 8.346 (+0.080) | +0.060 | +0.002 | +0.006 |
| Crowd | 7.144 | 7.154 (+0.010) | +0.001 | −0.006 | +0.004 |

A first run of the exit cabin, on the same builds as the deck, gave 8.217 and 8.258 (+0.041).

After the merge of main with #198 and #210, five interleaved runs of the exit cabin give 8.368 ms on main (9d60fc73f) and 8.392 ms on
the merge (2cfff74f3): +0.024 ms, within the noise. The leaving light pass takes 0.042 ms more, and the light volume pass 0.015 ms less
(`final/tables/timing-exit-cabin-main.txt`).

`final/pictures/merged-main-left-new-right.jpg` shows the deck, the exit cabin and the walk's frame 30 on main and on the merge,
and below them the foot of the left post at frame 30. The deck's dark pool stays gone, and #210's slit at the wall's foot stays closed.

### The reflected light on the near floor of the walk

The indirect specular light as a multiple of the light that rays give there, over four blocks of frames: 3.7 to 9.3 for the
base, and 2.1 to 5.6 for the new form. With the share taken on the surface's normal it was 16 to 57, because the map's lobe
brought the bright end of the corridor onto a floor that does not see it.

### The step on the deck's floor

The median of the indirect light on the floor at 7.5 to 8 m from the eye over the median at 6 to 6.5 m, in the five fifths of
the picture's width. 1 is no step. The base is bc21050a9 and the new build is 47d20e5f0.

| | Base | New |
|---|---|---|
| Specular | 1.38 to 1.52 | 1.21 to 1.25 |
| Diffuse | 0.98 to 1.12 | 0.98 to 1.13 |
| Display level, far minus near | +7.9 to +18.1 | +4.3 to +10.2 |

So about half of the step is gone, and the rest stays. The prototype's `map` state, which has no share, gave 1.08 to 1.14.
`final/tables/deck-floor-step.txt` holds each fifth, and `final/tools/deckstep.py` computes them.

### A surface on a face of its map's box

The review found this fault. The outermost surface of a map lies on a face of the map's box, and its pixels round to either side of
the face. A pixel just inside, with a reflection that leaves the box, read its own place in the map. In a 320 × 180 picture of
a hull's top that reflects a panel beyond the hull, 2,027 to 24,891 of 57,600 pixels did so, by the hull's size and turn. Now
a position near a face counts as on it from both sides, and no pixel does so. Both films and the stills of the deck, the exit
cabin, the walk's frame 30 and the row stay the same in every pixel. In the orbit cabin 19,018 pixels change, by at most 5 levels of 255. The
leaving light shader keeps its 190 vector registers and grows from 13,210 to 13,241 instructions. The GPU time was not measured again.

### Mutants

`final/tables/mutants.md` lists the hand-chosen mutants, with the test that kills each one.

## The prototype

The pictures and numbers in `pictures/` and `tables/` come from commit 69a208dd4, whose base is c2fd558e8 of #198. After the
merge of 43690ec80, the stills of the deck and the exit cabin were the same.

### The states of the switch

Reflection rays give the reflection of a surface up to the ray limit, a roughness of 0.5 by default. Their share fades
from 1 to 0 over the last 0.1 of roughness before the limit. The switch `TERTIUS_ROUGH_REFLECTIONS` says where the rest
of the reflection comes from:

| Value | Source of the rest |
|---|---|
| `volume` or unset | The base: the light volume's glossy lobe near the camera, which fades into the map from 5 to 8 m. |
| `map` | The map alone. |
| `map-scaled` | The map times the local light factor. |
| `map-darkened` | The map times the local light factor, held at 1 or less. |

The local light factor is the diffuse light that arrives at the pixel over the diffuse light that the map gives for the
same normal, both as luminance (Lazarov 2013). A map state reads no color of the glossy lobe, so no light counts twice.

`TERTIUS_TRACE_ROUGHNESS` sets the ray limit.

### Where the correction for the pixel's place works

Every map in these scenes has a box for `boxProjectedDirection`. The box encloses the bounding spheres of all meshes of the map,
so it is larger than the room, and the correction is weak:

| Scene | Box of the camera's map |
|---|---|
| Exit cabin | 32.5 × 32.5 × 42.7 m |
| Walk, frame 30 | 32.5 × 32.5 × 32.5 m |
| Row | 19.8 × 18.4 × 19.8 m |
| Deck | about 4,080 m on a side, so the read is practically uncorrected |

The boxes of the orbit cabin, the hand-off, the hallway and the crowd were not read.

### Results

- `map` removes the deck's dark pool, but it leaks. It gives the exit cabin's dark floor 9 to 13 times the traced
  reflection from 0 to 5 m, and it turns the walk pale.
- `map-scaled` makes the row's floor strips far too bright, because the factor goes far above 1 in a room that bounces
  light.
- `map-darkened` removes the deck's dark pool and keeps the exit cabin dark. It does not remove the floor's step in the
  exit cabin and in the walk, because the factor copies the step of the diffuse light.
- The orbit cabin, the hallway and the crowd have a roughness of 0.38 nearly everywhere. Rays cover them, so no state
  changes them at the default ray limit.
- The walk has new steps with every map state. One map face is drawn per frame, and the walk has four maps, so a face is
  24 frames old when it is drawn again. `map-darkened` steps by up to 36 levels at frame 86 and by 28 levels at frame 106.
  With every face drawn in each frame these two steps go away, but the right wall then brightens for about four frames
  from frame 90, and more tiles step in all.
- A ray limit of 0.3 removes the grain on the hand-off's dark floor and wall. In the row it loses the brown wall that the
  strips of roughness 0.3 and 0.4 reflect.

### Files

- `pictures/`: stills with the base on the left unless the name says otherwise, and the films of the walk. The films hold
  one exposure. The stills use their own settled exposure. The row's stills hold one exposure, except
  `row-base-left-map-scaled-right.jpg`.
- `tables/floor-step-and-traced.txt`: the floor's step on the deck, in the exit cabin and at frame 30 of the walk, and the
  engine's rough reflection over the path-traced one.
- `tables/floor-step-other-scenes.txt`: the floor's step in the other four scenes, with the share of pixels per roughness.
- `tables/row-levels.txt`: the row's mean level per roughness. `rays` traces rays at every roughness below 1.
  `dark0.4` and `dark0.3` are `map-darkened` with that ray limit.
- `tables/walk-steps.txt`, `tables/walk-steps-every-face-drawn.txt`: steps of tiles of the film that the neighbor frames
  do not share.
- `tables/change-against-base.txt`: how much of each still changes.
- `tables/timing-*.txt`: the GPU time on aleph. The trees `scaled`, `scaled04` and `scaled03` run `map-darkened` with the
  ray limits 0.5, 0.4 and 0.3.
- `tools/`: `ro_patch.py` and `ro_patch2.py` make the readout build. The other scripts take its pictures.
  `tools/path-trace/` is #197's CPU path tracer with a mode for the GGX lobe. In `tools/batch.sh`, `$S` is the work
  folder and `$W` the worktree.

The folder `final/` holds these files:

- `pictures/`: stills and films, the base on the left and the new build on the right. The base of the row is 7c382adb3 with
  the row's scene, because #198 does not have that scene.
- `tables/`: the steps of both films, the row's levels, the timing and the mutants.
- `tools/`: `pk4.py` and `pkh.py` find the steps, `hue.py` reads the row, and `lin2.py` compares the linear reflected light
  with the rays'.
