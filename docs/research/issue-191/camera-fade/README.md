# An emission fade by distance from the camera (#191, criterion 5)

Branch `issue-191-camera-fade`, from 88e5ef48d. The result is negative: the fade does not meet criterion 5, and it makes
three of the walk's five snaps worse.

## The fade

Each plane's sent light is multiplied by w = clamp((r1 − d) / (r1 − r0), 0, 1), in `planeRadiance` (`volume.glsl`, THE
EMISSION FADE). Every plane's light enters the sweeps there, for both bounces, for its own cell, for the cells that see
it through a tap, and for the taps that it closes.

- d = the plane's distance from the camera along the farthest axis (Chebyshev distance), in meters. The grids' corners
  are stored relative to the camera, so the camera is the origin, and d uses the camera's continuous position.
- r0 = the read's reach: the outer grid's half side less the read's span of 1.5 cells, 7.5 m for 18 cells of 1 m.
- r1 = the outer grid's half side less the snap slack of half a cell, 8.5 m. The camera stands up to half a cell off the
  grid's middle, so the box always reaches at least r1.

Both radii come from the outer grid's side and cell width, so a grid of 22 cells gets 9.5 and 10.5 m. A cell that lies
wholly inside r0, as every cell of the finer grids does, returns exactly 1. The plane's rate, and so its cover, stays
whole. The far store's mask stays the box.

w depends on the plane's place and the camera alone, so a snap does not change it. `LightVolumeEmissionFadeTests` shows
it: a panel at 7.8 m gives the same field at both placements of the outer grid, and a panel past r1 sends nothing.

## The walk

#189's walk (`walk-126.json`), main's held exposure of 4.0428934 stops, 127 frames. The largest step within one frame of
each snap, and the largest elsewhere, in levels of 255 (the rule of `snap-steps/tools/steps.py`):

| Film | Region | Snap 7 | 28 | 48 | 68 | 89 | Elsewhere |
|---|---|---|---|---|---|---|---|
| main 3e0aa5bc3 | end left | 2.65 | 8.74 | 5.81 | 6.15 | 0.84 | 3.05 |
| | end right | 3.09 | 2.96 | 3.32 | 3.34 | 0.41 | 2.23 |
| | side left | 0.88 | 2.44 | 1.05 | 1.20 | 0.86 | 7.18 |
| | side right | 0.81 | 1.28 | 1.12 | 1.01 | 0.42 | 6.74 |
| | floor | 0.81 | 0.71 | 1.07 | 0.84 | 0.17 | 1.17 |
| 88e5ef48d | end left | 0.53 | 3.06 | 3.83 | 1.40 | 5.82 | 2.46 |
| | end right | 7.64 | 8.14 | 4.00 | 0.44 | 0.45 | 4.55 |
| | side left | 1.59 | 2.03 | 0.65 | 4.04 | 2.05 | 5.35 |
| | side right | 3.54 | 2.83 | 0.22 | 3.25 | 0.44 | 6.06 |
| | floor | 2.91 | 3.06 | 1.03 | 7.04 | 5.07 | 11.03 |
| the camera fade | end left | 0.55 | 3.11 | 6.01 | 11.36 | 7.89 | 2.60 |
| | end right | 7.74 | 8.22 | 8.76 | 9.25 | 7.00 | 4.61 |
| | side left | 1.60 | 2.04 | 1.41 | 2.11 | 3.47 | 5.32 |
| | side right | 3.61 | 2.84 | 1.92 | 1.85 | 2.59 | 6.23 |
| | floor | 2.94 | 3.08 | 3.43 | 2.01 | 1.68 | 11.04 |

## Why the fade cannot remove the step

At a snap, a slab of cells enters the box at the leading face and one leaves at the trailing face. Lines of interior
cells that crossed the new slab now end on its planes. Each such line trades two terms at once:

1. It loses its far light T_d·F, because the new planes block it.
2. It gains the new planes' near light.

The fade removes the second term and keeps the first. The per-cell readouts of 88e5ef48d (ac5-exact) show both cases:

- At snap 28, the lost far light is the step. For example, cell (10, 5, 1) along direction [−1 1 3] falls from T_d = 0.90
  to 0.23 against F = 0.295, and its near light gains 0.007. The far store is drawn from the eye, so F is the light that
  the eye sees in that direction, while the cell's line ends on a surface that an in-box surface hides from the eye. The
  planes there are dark, so no near light replaces F. The fade changes nothing here: at snaps 7 and 28 its table equals
  88e5ef48d's within 0.1 levels.
- At snap 68, the new planes are lit. On 88e5ef48d their near light (up to +22.7 along one line) almost balanced the far
  light they blocked, and the end walls stepped by 1.40 and 0.44. With the fade, only the far loss remains, and they step
  by 11.36 and 9.25.

So the fade makes the step of each snap equal to its far loss. A fix must take the far term and the near term across the
snap together.

## Criteria 1 and 3

| Measure | main | 88e5ef48d | The camera fade |
|---|---|---|---|
| Deck floor row, indirect diffuse at 6.0–6.25 m → 8.0–8.25 m | 0.3637 → 0.3922 (×1.078) | 0.3864 → 0.3922 (×1.015) | 0.3863 → 0.3922 (×1.015) |
| Deck held band, 6.0–6.25 m → 8.0–8.25 m | ×1.855 | ×1.704 | ×1.715 |
| Deck held band, edges 6.5 → 7.5 m | ×1.650 | ×1.544 | ×1.552 |
| Hand-off at tick 540, indirect diffuse at 6.0–6.25 m → 8.0–8.25 m | — | 2.726 → 0.878 | 2.546 → 0.878 |

The field on the floor row over the map captured at each point (`reference-readout.py`, as in exact-far-light.md):

| Point | Deck, 88e5ef48d | Deck, fade | Cabin, 88e5ef48d | Cabin, fade |
|---|---|---|---|---|
| 3 m | 0.890 | 0.890 | 0.340 | 0.334 |
| 5 m | 0.800 | 0.800 | 0.611 | 0.611 |
| 7 m | 0.380 | 0.380 | 1.885 | 1.876 |

## Tests

| Class | Result |
|---|---|
| LightVolumeEmissionFadeTests (4, new) | pass. On 88e5ef48d the panel past r1 and the panel at 9.3 m fail. On the layer fade of ad79cbbf9 (k = 2) all four fail. |
| LightVolumeFurnaceTests (4), FarBorderTests (18), LightVolumeOuterEdgeTests (8), LightVolumeOpenAirTests (11) | pass |
| LightVolumeRenderTests (44, 1 skipped) | 2 fail, both by the fade's design |

The two failures:

- `ASunlitReflectorInTheOuterGridsLastCellSendsAllOfItsLight`: the reflector at 8.5 m lies at r1 and sends nothing.
- `AnEndWallLitAlongACorridorChangesNoMoreAtASnapThanBetweenTheStepsBesideIt(cell: 1, ahead: 2.3, emitter: 8)`: the
  emitter's face stands 8.37 to 8.55 m from the camera along the walk, so w falls from 0.13 to 0 on the way.

Neither test was re-pinned, because the fade does not meet criterion 5.

## Cost

`tools/ab-timing/ab_run.sh`, 5 interleaved runs of each tree, exports of 88e5ef48d and 293fa2776, medians in ms:

| Script | Light volume pass, 88e5ef48d | Light volume pass, fade | GPU frame, 88e5ef48d | GPU frame, fade |
|---|---|---|---|---|
| temporal-upscale-timing (deck) | 0.963 | 1.007 (+0.044) | 6.936 | 6.958 (+0.022, within the noise) |
| ter-kh4g-cabin-timing | 1.382 | 1.451 (+0.069) | 8.015 | 8.059 (+0.044, every run differs) |
| ter-kh4g-crowd-timing | 1.104 | 1.120 (+0.016) | 7.065 | 7.083 (+0.018, every run differs) |

## Files

- [pictures/walk-main-left-camfade-right.mp4](pictures/walk-main-left-camfade-right.mp4): the walk at 60 fps, main left,
  the camera fade right.
- [pictures/snap68-frames68-69-main-top-camfade-bottom.jpg](pictures/snap68-frames68-69-main-top-camfade-bottom.jpg):
  frames 68 and 69, main on top, the camera fade below.
