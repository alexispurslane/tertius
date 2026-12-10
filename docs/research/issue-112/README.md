# Rough reflections from the environment map (#112)

A prototype behind a research switch. No test covers it yet. The pictures and numbers come from commit 69a208dd4, whose
base is c2fd558e8 of #198. After the merge of 43690ec80, the stills of the deck and the exit cabin are the same.

## The states of the switch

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

## Where the correction for the pixel's place works

Every map in these scenes has a box for `boxProjectedDirection`. The box encloses the bounding spheres of all meshes of the map,
so it is larger than the room, and the correction is weak:

| Scene | Box of the camera's map |
|---|---|
| Exit cabin | 32.5 × 32.5 × 42.7 m |
| Walk, frame 30 | 32.5 × 32.5 × 32.5 m |
| Row | 19.8 × 18.4 × 19.8 m |
| Deck | about 4,080 m on a side, so the read is practically uncorrected |

The boxes of the orbit cabin, the hand-off, the hallway and the crowd were not read.

## Results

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

## Files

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
