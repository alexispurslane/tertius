# Steps at the grid snaps (#191, criterion 5)

Criterion 5 of #191: the steps at grid snaps on the walk's walls are no larger than main's.

## The corridor test

`LightVolumeRenderTests.AnEndWallLitAlongACorridorChangesNoMoreAtASnapThanBetweenTheStepsBesideIt(cell: 0.25, ahead:
1.6, emitter: 5.5, baffle: 1.72)` failed at 73712b862. Its step at the 0.25 m grid's snap was 1.454e-4 against a bound
of 1.431e-4.

| Tree | Step at the snap | Bound |
|---|---|---|
| main 3e0aa5bc3 | 1.276e-4 | 1.299e-4 |
| 032d95eb9 (cosine weights) | 1.257e-4 | 1.274e-4 |
| 73712b862 (solid-angle weights) | 1.454e-4 | 1.431e-4 |
| the hand-over's fill | 6.131e-5 | 6.814e-5 |

The cause:

1. The wall cell at z 1.5 to 1.75 m lies in the 0.25 m grid's fading layer before the snap. Its share is 0.004, so it
   hands almost all of its light over to the 0.5 m cell at its place. The coarser cell's center lies behind the wall,
   so the wall closes the hand-over's line. Its own plane closes it, so the hand-over has no hit, and the closed share
   was lost. The cell went dark.
2. After the snap, the same cell is an interior cell of the grid's border layer. Its border taps take the wall's coarse
   plane as their hit. Its emission rose from 0.0184 to 0.0758.
3. That jump reaches the end wall as bounce light. With black corridor walls, the end wall's light is continuous across
   the snap.
4. The filter's solid-angle weights (513f219b2) grew the step. The tilted directions, whose light jumped most, weigh
   0.4146 sr against the diagonals' 0.3271 sr. The 0.25 m grid's +z lobe at the wall jumped by 0.002772 with cosine
   weights and by 0.002958 with solid-angle weights. The test's margin on main was only 1.8%, so this was enough.

The fix (THE HAND-OVER'S FILL in `volume_prep.comp`): the hand-over is separated in every case, so its closed share
takes the light of the surface that closed it. The hit gives it when a plane of another cell closed the line. The
cell's own planes give it when one of them did. `LightVolumeFurnaceTests.AWallCellInTheFinestGridsFadingLayerTakesTheWallsRadianceFromEveryDirection`
failed first: the lowest wall entry read 0.023 of the walls' glow (median 0.966). With the fill it reads 0.966 (median
1.000).

A second variant gave the closed share to the cell's own transport instead. It also passed both tests, but the end
wall's light in the corridor test bumped one step before the snap (0.008246, 0.008412, 0.008189). The fill shows no
bump.

## The walk

#189's walk (`scripts/walk-126.json` of issue-189), main's held exposure of 4.0428934 stops, 127 frames. The step of a
frame is #189's rule (`tools/popsnap.py` of issue-189, and [tools/steps.py](tools/steps.py) for every frame). The table
gives the largest step within one frame of each snap, and the largest elsewhere, in levels of 255.

| Film | Region | Snap 7 | 28 | 48 | 68 | 89 | Elsewhere |
|---|---|---|---|---|---|---|---|
| main | end left | 2.65 | 8.74 | 5.81 | 6.15 | 0.84 | 3.05 |
| | end right | 3.09 | 2.96 | 3.32 | 3.34 | 0.41 | 2.23 |
| | side left | 0.88 | 2.44 | 1.05 | 1.20 | 0.86 | 7.18 |
| | side right | 0.81 | 1.28 | 1.12 | 1.01 | 0.42 | 6.74 |
| | floor | 0.81 | 0.71 | 1.07 | 0.84 | 0.17 | 1.17 |
| head 73712b862 | end left | 1.81 | 4.44 | 8.40 | 4.66 | 9.96 | 3.10 |
| | end right | 7.29 | 8.37 | 7.32 | 2.85 | 3.16 | 4.35 |
| | side left | 2.87 | 3.57 | 3.39 | 1.76 | 7.16 | 5.56 |
| | side right | 5.45 | 4.71 | 2.22 | 2.00 | 4.36 | 6.67 |
| | floor | 3.28 | 3.94 | 2.41 | 5.54 | 4.77 | 10.39 |
| the fill | end left | 1.81 | 4.44 | 8.40 | 4.66 | 9.96 | 3.10 |
| | end right | 7.29 | 8.37 | 7.32 | 2.85 | 3.16 | 4.35 |
| | side left | 2.87 | 3.56 | 3.39 | 1.76 | 7.14 | 5.56 |
| | side right | 5.45 | 4.71 | 2.22 | 2.00 | 4.31 | 6.66 |
| | floor | 3.22 | 3.94 | 2.41 | 5.54 | 4.77 | 10.39 |

The fill does not change the walk. The walk's snap steps are larger than main's on every region and do not meet
criterion 5.

The steps are the outer 1 m grid's snaps. `TERTIUS_DEBUG_VOLUME_SNAP` moved one grid's snap by half a cell at a time:

| Grid moved | Where the steps fall |
|---|---|
| 0.25 m | 7, 28, 48, 68, 89 (unchanged) |
| 0.5 m | 7, 28, 48, 68, 89 (unchanged) |
| 1 m | 17, 38, 58, 79, 99 (every step moves by 10 frames) |

With the 1 m grid moved, the end walls step by up to 11.6 and 13.0 levels.

A bisect of the walk on the #191 branch:

| Commit | Largest wall step at a snap |
|---|---|
| main 3e0aa5bc3 | 8.74 |
| 245e63b5c (the far store feeds the outer border), 065a98bc0 (the outer fade removed) | up to 59 |
| 829327e27 | 15.28 (end left), 11.90 (side left) |
| 8c09f1704, 032d95eb9 | 9.61 (end left), 8.13 (end right), 6.98 (side left), 5.23 (side right) |
| 73712b862 | 9.96, 8.37, 7.16, 5.45 |

So the excess came with #189's variant D: the far store as the border's input, and the outer grid without its fade.
#189 predicted that cost (its section 4: up to 10 levels against 6 on main) and left the cause open: the far store's
own snap, or the border cells that change at a snap. The solid-angle weights add at most 0.35 levels. The outer grid
no longer fades, so at its snap every border cell changes at once. Each step is then the mismatch between the far
store's light and the volume's own transport at the cells that change. This is not yet measured cell by cell.

## Faults found on the way, not fixed

- A plane in a grid's last layer sends nothing along a direction that leaves the grid, because it sees no tap
  downstream there (`planeRates`). In the glowing corridor, cell (5, 3, 0) reads 0 along direction 19.
- A border tap's first leg ends at the source cell's center, which can lie inside a wall slab. A border wall cell's
  directions toward the wall then read about 0.31 of the walls' glow at a share of 1, for example cell (7, 3, 0) along
  direction 10.

## Files

- [pictures/walk-main-left-fix-right.mp4](pictures/walk-main-left-fix-right.mp4): the walk, main left, the fill right,
  60 fps.
- [pictures/walk-fix-left-outer-snap-shifted-right.mp4](pictures/walk-fix-left-outer-snap-shifted-right.mp4): the fill
  left, the same tree with the 1 m grid's snap moved by half a cell right.
- [pictures/snap89-main-top-fix-bottom.jpg](pictures/snap89-main-top-fix-bottom.jpg): frames 88 and 89, main on top,
  the fill below.
- [diagnostics.patch](diagnostics.patch): the diagnostic tests that read the corridor's rows, fields, taps and
  emission across the snap (`DIAG_BLACK=1` blacks the corridor's walls).
- [tools/steps.py](tools/steps.py): the step of every frame per region.
