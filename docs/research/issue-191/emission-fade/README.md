# An emission-only fade at the outer grid's border (#191, criterion 5)

Branch `issue-191-emission-fade`, from 88e5ef48d. A research prototype without tests. The result is negative: the fade
does not meet criterion 5 at any width, and it adds a snap step of its own.

## The fade

`TERTIUS_VOLUME_EMISSION_FADE=k` multiplies a plane's sent light by a factor in `planeRates` (`volume_prep.comp`).
Every plane's light enters the sweeps there, for both bounces, for its own cell, for the cells that see it through a
tap, and for the taps that it closes. So the factor applies once. The plane's rate, and so its cover, stays whole.

```glsl
float emissionFade(int gCell)
{
    uint cells = pass.word >> 8u;
    int level = levelOfCell(gCell);
    if (cells == 0u || level != Levels - 1)
        return 1.0;
    ivec3 c = coordinates(level, gCell - firstCellOf(level));
    ivec3 d = min(c, sideOf(level) - 1 - c);
    return min(1.0, (float(min(d.x, min(d.y, d.z))) + 0.5) / float(cells));
}
...
    rad = planeRadiance(k, an.w, bounceNumber) * emissionFade(gCell);
```

- `cells` = k, the width of the fade in cells of the outer grid. It rides in the prep's push word above the bounce number.
- `c` = the cell's coordinates in the outer grid, 0 to 17 on each axis.
- `d` = the number of whole cells between the cell and each pair of box faces. `min(d) + 0.5` is the distance in cells
  from the cell's center to the nearest box face.
- The factor is 0.5 in the border layer and 1 inside for k = 1. It is 0.25, 0.75 and 1 for k = 2.

k = 0 reproduces 88e5ef48d's walk, deck and cabin takes bit for bit.

## The walk

The largest step within one frame of each snap, levels of 255 ([tools/sum.py](tools/sum.py), the rule of
`snap-steps/tools/steps.py`):

| Region | main | 88e5ef48d | k = 1 | k = 2 |
|---|---|---|---|---|
| end left | 8.74 | 5.82 | 4.70 | 6.50 |
| end right | 3.34 | 8.14 | 8.04 | 7.81 |
| side left | 2.44 | 4.04 | 1.97 | 1.90 |
| side right | 1.28 | 3.54 | 3.47 | 3.25 |
| floor | 1.07 | 7.04 | 9.24 | 9.64 |

The end right and side right walls stay above main at every width. The worst step is the end right wall at frames 28
to 29: it falls by 9.1 levels on 88e5ef48d and by 8.9 with k = 2, against 4.7 on main.

## Why the fade cannot remove the step

The fade makes each plane's light depend on its layer in the outer grid. At a snap every cell changes its layer, so
every faded plane changes its light at once. A plane that enters the box at the face gains 1/(2k) of its light, a
plane that moves within the fade gains 1/k, and a plane that leaves the fade gains 1/(2k). For a wall that runs through the whole fade, the sum of these gains equals the
full light that the plane at the face gained without the fade. So the fade moves the step deeper into the box. It does
not make it smaller.

The cells' mean lobes across snap 28 show this ([layers28-k2.txt](layers28-k2.txt), the tool `layers.py` of
ac5-exact on the dump of frames 28 and 29):

| Layer after the snap | 88e5ef48d, change of the near light | k = 2 |
|---|---|---|
| 1 (just became interior) | +0.906 (+16.8% of the layer's mean lobe) | +1.220 (+31.8%) |
| 2 | +0.544 | +0.886 |
| 16 | −0.401 | −0.696 |
| 17 (just became border) | −0.730 (−16.7%) | −0.971 (−28.9%) |

The far part changes by the same small amounts as before (below 0.02 of a lobe of about 6).

`AnEndWallLitAlongACorridorChangesNoMoreAtASnapThanBetweenTheStepsBesideIt(cell: 1, ahead: 2.3, emitter: 8)` shows the
same fault with one emitter. The emitter enters the fade's outer layer at the snap. The end wall's red halves at k = 1
(0.005736 to 0.002887) and falls to a third at k = 2 (0.004282 to 0.001425).

The step at the box's face is a mismatch: before the snap the line of a border cell leaves the box and takes the far
light T·F of the wall beyond, and after the snap it meets the wall's plane and takes its near light. In the dump the
far lobe F of these lines is often 0 where the near light is 30 to 120. The fade lowers the near side further from F,
so it widens that mismatch.

## Criterion 1 at each width

Deck floor row, column 0.47, indirect diffuse as composited (scene luminance) inside the reach (6.0 to 6.25 m) and
past it (8.0 to 8.25 m), [tools/ac1.py](tools/ac1.py). Band step of the held image (display-linear, `band.py` of dk2).

| Tree | Indirect diffuse in → past | Band 6.0–6.25 → 8.0–8.25 m | Band edges 6.5 → 7.5 m |
|---|---|---|---|
| main | 0.3637 → 0.3922 (×1.078) | ×1.856 | ×1.660 |
| k = 0 (88e5ef48d) | 0.3864 → 0.3922 (×1.015) | ×1.705 | ×1.552 |
| k = 1 | 0.3864 → 0.3922 (×1.015) | ×1.710 | ×1.556 |
| k = 2 | 0.3864 → 0.3922 (×1.015) | ×1.716 | ×1.561 |

Hand-off at tick 540, column 0.2 on the shadowed ground (exposure 0, bloom off):

| Tree | Indirect diffuse, mean of 4.5 to 5.75 m | 6.0–6.25 m | 8.0–8.25 m |
|---|---|---|---|
| k = 0 | 2.61 | 2.73 | 0.878 |
| k = 1 | 2.59 | 2.55 | 0.878 |
| k = 2 | 2.58 | 2.54 | 0.878 |

The fade does not change criterion 1. The hand-off's field gives about 3 times the map's light past the reach with
or without the fade.

## Tests at each width

| Class | k = 0 | k = 1 | k = 2 |
|---|---|---|---|
| LightVolumeFurnaceTests (4) | pass | pass | pass |
| FarBorderTests (18) | pass | pass | pass |
| LightVolumeOuterEdgeTests (8) | pass | pass | pass |
| LightVolumeOpenAirTests (11) | pass | pass | pass |
| LightVolumeRenderTests (44, 1 skipped) | pass | 2 fail | 2 fail |

The two failures:

- `ASunlitReflectorInTheOuterGridsLastCellSendsAllOfItsLight`: 0.488 at k = 1 and 0.325 at k = 2, bound 0.85 to 1.15.
  The fade removes the light that this test asks for.
- The corridor snap test above: step 0.002916 against a bound of 0.001481 (k = 1), and 0.002902 against 0.001471
  (k = 2).

The closed halls read red 0 and the closed cube 0 at every step for every width.

## The near light that the fade loses

Change of the held frame's mean, levels of 255 ([tools/loss.py](tools/loss.py)):

| Scene | k = 1 | k = 2 |
|---|---|---|
| Deck (−3.1382258 stops, mean 99.71) | −0.021 | −0.038 |
| Cabin (0.036819458 stops, mean 91.10) | −0.043 | −0.100 |

## Files

- [pictures/walk-main-left-fade-k2-right.mp4](pictures/walk-main-left-fade-k2-right.mp4): the walk at 60 fps, main
  left, k = 2 right.
- [pictures/snap28-frames28-29-main-top-k2-bottom.jpg](pictures/snap28-frames28-29-main-top-k2-bottom.jpg): frames 28
  and 29, main on top, k = 2 below.
