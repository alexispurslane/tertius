# Per-face light (issue #73, pull request #76)

The directional light volume's shading pass evaluated the lights once per lighting group of 4 x 4 x 4 cells, at the group's mean place, which could stand in light that none of its surfaces got. Since #73 it evaluates them once per cell face with paint, at that face's own surface place, 5 cm off the surface. `ARCHITECTURE.md` ("The shading pass evaluates the scene lights...") describes the design; this folder holds the pictures and the measurements of #73.

Every picture and video uses the fixed lunar shuttle (`model.glb` sha256 5fa69fb0be66...).

## Pictures

| File | What it shows |
|---|---|
| `walk-main-366e3e4c6-left-head-7e72d6265-right.mp4` | The corridor walk (`tools/research73/walk.json` of research/issue-73-dump), 180 frames at the game's 60 fps, rendered on the Mac at 1280 x 720 with the exposure held at 2.2586665 stops. Left: main 366e3e4c6. Right: #76's branch at 7e72d6265, with main 366e3e4c6 merged. Both have contact occlusion. Main's right wall turns yellow at the 0.5 m grid's snaps; the branch stays neutral. |
| `walk-frame-127-main-366e3e4c6-left-head-7e72d6265-right.jpg` | Frame 127 of that video, the frame of #67's step. |
| `stills-corridor-main-vs-face.jpg`, `stills-cockpit-main-vs-face.jpg`, `stills-deck-main-vs-face.jpg` | Stills of a frozen world on the Linux RTX 2000 Ada, research job 393b6775, 1280 x 720: the corridor at the walk's frame 127 (exposure 2.2586665 stops), the cockpit (3.0475311) and the deck (-0.052947998), each main's settled exposure. Left: main cfb6320d2. Right: research/issue-73-word d19637c7a, an earlier build of per-face light on cfb6320d2 (one place word along the face's normal, a tenth of a cell off). Both sides lack contact occlusion, so the pairs stay valid. |
| `snap-pair-05m-step-96-97.jpg` | Before (frame 96) and after (frame 97) of the 0.5 m grid's snap along z: the lower right wall brightens by 11.1 levels. The Mac's walk of c4fc0bfb1 (three place words, a tenth of a cell off) with the snap-offset research hook unset, base c0b1d63bf without contact occlusion, exposure 2.2586665. |
| `snap-pair-1m-step-30-31.jpg` | The same walk at the 1 m grid's snap along z, frames 30 and 31: the ceiling darkens by 8.5 levels. |
| `snap-pair-map-lag-127-154.jpg` | The same walk, frames 127 and 154: the right wall fades by 28.1 levels with the environment map's lag (#74). |
| `snap-pair-view-96-109.jpg` | The same walk, frames 96 and 109: the floor fades by 21.4 levels with the view. |

The outlined analysis video of the patches (`walk-head-patches.mp4`), the patch maps and the crops stay in the lead's git-ignored `captures/issue73/` as analysis.

## The patches of the walk by cause

The patch measure (`captures/issue73/patches73.py`) finds areas of at least 1% of the frame that step by more than 3 levels of luminance in one frame or fade by more than 6 levels over 10 frames, along the walk's own optical flow and without glare. `attrib73.py` gives each of the 159 events of the walk above to the set that explains at least half of it: a grid's placement (the walk with that grid moved by one cell less the walk), the environment map's lag (the walk less the walk with every map face redrawn each draw), or else the view. "Certain" means one set explains at least 80% and no other 30%. This attribution uses no volume-off control, so it stands. Its one limit: the settled environment map's own steps count as "view".

This table compares picture with picture. The patch measure's other mode, `--control` (the walk less the same walk with the light volume off), does not give the volume's part alone. Such a difference holds the volume's own light and the negative of every light that the volume scales. The volume scales the eye's environment map by its transmission, about 0.045 on the corridor's walls, so the difference holds about 95% of the map's light with the opposite sign (#90). #94 makes a control that removes only the volume's own light. Until it exists, compare picture with picture, or dump the terms.

| cause | step patches | fade patches | changed area x levels | certain / best reading | issue |
|---|---|---|---|---|---|
| view | 25 (26%) | 39 (63%) | 13.95 (34%) | 0 / 64 | none (real change from the view) |
| map lag | 9 (9%) | 19 (31%) | 13.36 (32%) | 7 / 21 | #74 (the environment map's lag) |
| grid 0.5 m (step) | 45 (46%) | 0 (0%) | 7.46 (18%) | 37 / 8 | #75 (cells at a border, 0.5 m snap) |
| grid 1 m (step) | 14 (14%) | 0 (0%) | 5.28 (13%) | 2 / 12 | #75 (cells at a border, 1 m snap) |
| grid 1 m (fade) | 0 (0%) | 3 (5%) | 0.48 (1%) | 0 / 3 | #75 (fade of the 1 m grid) |
| grid 0.25 m (step) | 4 (4%) | 0 (0%) | 0.47 (1%) | 2 / 2 | #75 (cells at a border, 0.25 m snap) |
| grid 0.5 m (fade) | 0 (0%) | 1 (2%) | 0.18 (0%) | 0 / 1 | #75 (fade between grids, 0.5 m) |

## Which move of the 0.5 m grid steps the walls

The walk with the 0.5 m grid moved by one whole cell along +z, +x, +y and -z, against the walk, at the 45 step patches that the 0.5 m grid explains (levels of luminance; the step is the patch's own change in one frame).

| # | frame | surface | step c | moved +z | moved +x | moved +y | moved -z |
|---|---|---|---|---|---|---|---|
| 21 | 107 | right wall | -6.4 | +6.1 | -0.1 | -0.1 | +0.3 |
| 30 | 127 | right wall | -5.5 | +5.2 | -0.0 | -0.1 | -0.3 |
| 32 | 107 | left wall | -5.5 | +5.9 | -0.3 | -0.1 | +2.3 |
| 41 | 25 | right wall | -5.1 | +4.9 | +3.2 | +0.0 | -6.6 |
| 46 | 87 | left wall | -7.4 | +6.4 | -0.1 | +0.2 | -1.3 |
| 51 | 36 | left wall | -10.5 | +10.9 | +5.0 | -0.0 | +0.8 |
| 55 | 127 | left wall | -5.6 | +5.4 | -0.2 | +0.0 | +3.7 |
| 59 | 66 | right wall | -6.3 | +6.7 | -0.2 | +0.1 | -1.2 |
| 72 | 77 | left wall | -5.8 | +4.8 | -0.2 | -0.0 | -5.6 |
| 76 | 137 | left wall | +5.7 | -6.8 | -0.1 | -0.0 | -4.5 |
| 77 | 77 | left wall | -6.4 | +6.4 | +4.2 | +0.3 | -2.9 |
| 78 | 97 | right wall | +11.1 | -12.0 | -0.1 | +0.1 | -6.0 |
| 80 | 56 | right wall | -6.4 | +6.5 | -2.2 | -0.1 | -2.2 |
| 81 | 46 | right wall | -5.7 | +7.0 | -1.8 | +0.0 | +0.3 |
| 82 | 87 | left wall | -5.7 | +6.6 | +3.1 | +0.2 | -1.1 |
| 86 | 46 | right wall | -5.7 | +7.0 | -1.8 | +0.0 | +0.3 |
| 92 | 25 | left wall | -5.1 | +4.9 | +3.2 | +0.0 | -6.6 |
| 93 | 15 | left wall | -6.0 | +6.2 | +4.4 | +0.0 | -2.1 |
| 94 | 77 | right wall | +8.2 | -8.1 | -0.1 | +0.0 | -5.3 |
| 101 | 66 | left wall | -4.9 | +5.6 | +3.7 | +0.1 | -1.7 |
| 104 | 107 | left wall | -5.5 | +5.8 | +0.1 | -0.2 | +1.0 |
| 105 | 152 | right wall | -8.3 | +9.7 | +0.0 | +0.0 | +2.7 |
| 106 | 56 | left wall | -6.4 | +6.5 | -2.2 | -0.1 | -2.2 |
| 109 | 137 | right wall | -6.6 | +7.1 | -0.0 | -0.0 | -1.6 |
| 111 | 117 | right wall | -5.7 | +5.6 | -0.0 | -0.2 | -3.6 |
| 115 | 46 | left wall | -4.9 | +5.6 | +5.0 | +0.0 | -0.4 |
| 116 | 36 | right wall | -6.8 | +7.5 | -1.1 | -0.0 | -4.9 |
| 120 | 97 | left wall | -6.8 | +7.6 | +0.6 | +0.1 | -2.6 |
| 123 | 87 | right wall | +7.6 | -7.7 | -0.1 | +0.0 | +0.7 |
| 125 | 77 | right wall | -6.7 | +7.9 | -0.0 | +0.1 | -5.3 |
| 127 | 127 | right wall | -5.5 | +5.2 | -0.0 | -0.1 | -0.3 |
| 129 | 36 | right wall | -5.9 | +6.9 | -0.5 | -0.0 | -3.4 |
| 131 | 5 | left wall | -4.3 | +4.2 | +1.3 | +0.0 | -1.2 |
| 133 | 137 | left wall | +4.0 | -5.7 | -0.2 | +0.0 | -4.1 |
| 135 | 46 | left wall | -5.7 | +6.1 | +4.0 | -0.0 | -2.0 |
| 136 | 127 | right wall | -4.8 | +3.0 | -0.1 | -0.3 | +2.3 |
| 139 | 5 | right wall | -5.8 | +5.9 | -1.1 | +0.0 | -2.9 |
| 140 | 5 | floor | -4.2 | +4.4 | -0.1 | -0.0 | -1.6 |
| 141 | 137 | left wall | +3.9 | -5.5 | -0.1 | +0.1 | -3.5 |
| 144 | 15 | right wall | -5.1 | +6.1 | -1.0 | -0.0 | -2.5 |
| 149 | 137 | right wall | -4.7 | +5.1 | -0.0 | -0.0 | -0.6 |
| 152 | 56 | left wall | -4.9 | +4.7 | -0.2 | -0.0 | -4.5 |
| 153 | 152 | left wall | -5.1 | +3.0 | -0.0 | +1.8 | +0.8 |
| 155 | 137 | left wall | +3.5 | -5.1 | -0.1 | +0.1 | -2.8 |
| 157 | 137 | ceiling | +4.8 | -5.8 | -0.1 | +0.1 | -3.3 |

Median |step| 5.7 over 45 events; median |change| per move: +z 6.1, +x 0.2, +y 0.0, -z 2.3

## What only a grid's placement changes (#67's measure)

For each frame of the walk, the walk against the walk with one grid moved by one whole cell along z: the mean |difference| of luminance (smoothed with sigma 1.5% of the height, without glare) per screen region, then over the walk its largest and median value. Main is c0b1d63bf with the hook, the head c4fc0bfb1 with the hook.

| build | grid moved | region | largest (levels) | at frame | median (levels) | 95th pixel of the largest frame |
|---|---|---|---|---|---|---|
| main | 0.25 m | left wall | 4.28 | 151 | 0.56 | 9.2 |
| main | 0.25 m | right wall | 24.49 | 148 | 0.59 | 46.0 |
| main | 0.25 m | ceiling | 7.48 | 148 | 0.30 | 14.4 |
| main | 0.25 m | floor | 1.49 | 87 | 0.03 | 3.1 |
| main | 0.25 m | far end | 4.23 | 149 | 0.02 | 15.0 |
| main | 0.25 m | whole frame | 10.89 | 148 | 0.49 | 42.0 |
| main | 0.5 m | left wall | 8.19 | 131 | 2.59 | 17.0 |
| main | 0.5 m | right wall | 61.06 | 134 | 5.08 | 116.7 |
| main | 0.5 m | ceiling | 33.52 | 131 | 2.17 | 68.9 |
| main | 0.5 m | floor | 10.12 | 102 | 1.55 | 39.2 |
| main | 0.5 m | far end | 12.41 | 134 | 0.69 | 78.8 |
| main | 0.5 m | whole frame | 23.91 | 134 | 3.13 | 96.6 |
| main | 1 m | left wall | 10.87 | 126 | 3.13 | 26.0 |
| main | 1 m | right wall | 23.13 | 73 | 1.17 | 63.7 |
| main | 1 m | ceiling | 15.31 | 30 | 2.86 | 38.4 |
| main | 1 m | floor | 6.60 | 73 | 1.16 | 22.5 |
| main | 1 m | far end | 12.92 | 70 | 2.83 | 40.9 |
| main | 1 m | whole frame | 11.02 | 73 | 2.33 | 47.1 |
| head | 0.25 m | left wall | 1.24 | 148 | 0.03 | 4.7 |
| head | 0.25 m | right wall | 1.31 | 172 | 0.03 | 4.7 |
| head | 0.25 m | ceiling | 0.73 | 147 | 0.02 | 4.4 |
| head | 0.25 m | floor | 0.02 | 46 | 0.00 | 0.1 |
| head | 0.25 m | far end | 0.11 | 141 | 0.01 | 0.4 |
| head | 0.25 m | whole frame | 0.81 | 161 | 0.03 | 3.4 |
| head | 0.5 m | left wall | 5.15 | 116 | 2.11 | 10.7 |
| head | 0.5 m | right wall | 5.39 | 115 | 2.70 | 16.4 |
| head | 0.5 m | ceiling | 4.78 | 136 | 1.40 | 7.2 |
| head | 0.5 m | floor | 2.66 | 179 | 0.71 | 8.9 |
| head | 0.5 m | far end | 2.36 | 131 | 0.11 | 6.6 |
| head | 0.5 m | whole frame | 4.31 | 114 | 2.03 | 11.6 |
| head | 1 m | left wall | 11.12 | 126 | 3.56 | 25.9 |
| head | 1 m | right wall | 5.38 | 9 | 1.30 | 17.3 |
| head | 1 m | ceiling | 17.52 | 30 | 3.30 | 40.5 |
| head | 1 m | floor | 2.43 | 4 | 0.89 | 5.0 |
| head | 1 m | far end | 14.87 | 70 | 2.94 | 42.8 |
| head | 1 m | whole frame | 6.67 | 126 | 2.60 | 23.4 |

## Wrong first-bounce light per grid (#73's replay)

The wrong light of a grid is the sum over its faces with paint of |sent - right| (area x radiance) over the sum of the right light, where "right" is the area-weighted mean light of the face's first 16 captured fragments. Research job a7271df5 (research/issue-73-dump on c0b1d63bf), the corridor at the worker's tick 1257 and the deck at tick 399, grids 0.25, 0.5 and 1 m:

| Scene | Place | Stand-off 0 | 0.05 cell | 0.1 cell | 0.2 cell |
|---|---|---|---|---|---|
| Corridor | three words | 0.008, 0.017, 0.151 | 0.008, 0.017, 0.143 | 0.008, 0.015, 0.139 | 0.008, 0.012, 0.156 |
| Corridor | one word | 0.019, 0.043, 0.179 | 0.013, 0.030, 0.153 | 0.010, 0.022, 0.159 | 0.009, 0.015, 0.154 |
| Deck | three words | 0.257, 0.016, 0.095 | 0.239, 0.020, 0.123 | 0.233, 0.024, 0.166 | 0.187, 0.036, 0.251 |
| Deck | one word | 0.323, 0.068, 0.178 | 0.311, 0.038, 0.149 | 0.299, 0.042, 0.176 | 0.287, 0.054, 0.240 |

Research job cdc73c2b (research/issue-73-dump at 5955ab848), the same places, the place that ships against two by two places per face (#78):

| Scene | Faces with paint | One place, 5 cm (ships): 0.25, 0.5, 1 m | 2 x 2 places, 5 cm: 0.25, 0.5, 1 m |
|---|---|---|---|
| Corridor, tick 1257 | 6,301 | 0.008, 0.015, 0.143 | 0.007, 0.008, 0.074 |
| Deck, tick 399 | 4,799 | 0.171, 0.023, 0.132 | 0.121, 0.011, 0.067 |

A face's first 16 fragments depend on the raster's order, so the right light moves by about 0.01 between runs.
