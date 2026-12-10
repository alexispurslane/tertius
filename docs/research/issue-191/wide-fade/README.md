# A wider fade from the light volume to the map at the eye (#191)

**Result: the volume's light now fades into the map at the eye from 5 to 8 m on a smooth curve, and not from 6.5 to 7.5 m on a line.** By eye, the band is no plainer than on main in any of the four scenes. The numbers disagree with the eye at the sides of the orbit cabin's floor and on two wall rows of the exit cabin. The leaving light pass costs 0.014 to 0.030 ms more, and the frame's change is within the noise.

Names in this file:

- Main = 3e0aa5bc3.
- Now = the branch before the change: 3891db7f1 for the comparison of the variants, the checks of the 8 m end and the deck's diffuse step, and 74574394c, with the border-line fix, for the films and the cost.
- Wide = variant B on the same base: 808ebb5e9 on 3891db7f1, and the merge 725b35147 on 74574394c. The pictures show the merge.
- The map = the environment map captured at the eye.
- Distances are the largest of the three axes' distances from the camera, unless a table says otherwise. Levels are display levels of 255 (Rec. 709 luma).

The rule is `mapFadeShare` in `volume_receive.glsl` (THE MAP'S FADE). `ARCHITECTURE.md`, "The map's fade", describes it.

## The variants

| Variant | The volume alone up to | The map alone from | Curve |
|---|---|---|---|
| Now | 6.5 m | 7.5 m | line |
| Now + curve | 6.5 m | 7.5 m | smoothstep |
| A | 6.5 m | 8.0 m | smoothstep |
| B, chosen | 5.0 m | 8.0 m | smoothstep |
| C | 4.5 m | 7.5 m | smoothstep |

Each cell of the next table gives two numbers for the floor. The first is the step of `../band-stills/band.py`: the level at 7.5 to 8 m minus the level at 6 to 6.5 m, by the distance from the outer grid's middle. The second is the largest change over any 0.5 m between 4 and 9 m, and the distance where that 0.5 m starts.

| Scene, part of the width | Main | Now | Now + curve | A | B | C |
|---|---|---|---|---|---|---|
| Orbit cabin, 0 to 0.2 | -5.2; -4.0 at 8.25 | -19.9; -9.2 at 6.62 | -19.9; -10.2 at 6.75 | -18.9; -8.9 at 7.00 | -14.1; -6.0 at 6.25 | -11.1; -6.1 at 5.50 |
| 0.2 to 0.4 | +5.7; +3.0 at 6.38 | -8.0; -4.8 at 6.62 | -7.3; -6.0 at 6.88 | -7.0; -4.2 at 7.00 | -3.0; -2.2 at 6.12 | 0.0; -2.0 at 5.50 |
| 0.4 to 0.6 | +11.2; +5.0 at 6.38 | +0.7; +3.7 at 7.50 | +0.7; +3.9 at 7.50 | +1.0; +3.0 at 8.25 | +4.2; +3.4 at 7.50 | +6.2; +4.0 at 7.50 |
| 0.6 to 0.8 | +6.0; +3.0 at 6.38 | -7.2; -4.8 at 6.88 | -7.2; -6.0 at 6.62 | -7.0; -4.3 at 7.25 | -3.0; -2.0 at 6.12 | 0.0; -2.0 at 5.38 |
| 0.8 to 1 | -5.2; -3.9 at 7.38 | -19.9; -9.9 at 6.62 | -20.1; -10.9 at 6.75 | -18.9; -8.0 at 6.88 | -14.2; -6.4 at 6.50 | -11.2; -5.9 at 6.00 |
| Exit cabin, 0.2 to 0.4 | +107.9; +63.1 at 6.50 | +141.0; +88.0 at 6.50 | +141.3; +103.6 at 6.62 | +133.0; +79.4 at 6.75 | +67.8; +47.8 at 5.38 | +36.9; +51.1 at 5.12 |
| 0.4 to 0.6 | +93.9; +52.6 at 6.50 | +114.4; +69.1 at 6.50 | +115.1; +82.1 at 6.62 | +105.4; +60.7 at 6.75 | +57.9; +42.5 at 5.38 | +32.2; +42.5 at 5.25 |
| Deck, 0 to 0.2 | +26.8; +13.0 at 6.62 | +29.7; +14.9 at 6.62 | +29.7; +18.1 at 6.75 | +27.8; +13.0 at 7.00 | +18.8; +8.0 at 6.50 | +13.1; +7.7 at 5.38 |
| 0.2 to 0.4 | +23.0; +11.9 at 6.62 | +23.4; +12.0 at 6.62 | +24.0; +15.0 at 6.75 | +22.0; +11.0 at 6.88 | +15.1; +6.9 at 6.50 | +11.1; +6.7 at 5.75 |
| 0.4 to 0.6 | +17.7; +9.8 at 6.62 | +15.2; +8.1 at 6.62 | +15.2; +10.0 at 6.75 | +14.7; +7.0 at 6.88 | +10.3; +4.3 at 6.62 | +7.9; +4.7 at 5.62 |
| 0.6 to 0.8 | +12.2; +7.0 at 6.62 | +12.1; +7.2 at 6.75 | +12.2; +8.9 at 6.75 | +10.9; +6.8 at 6.75 | +8.9; +4.0 at 6.75 | +6.9; +4.0 at 5.88 |
| 0.8 to 1 | +9.9; +6.0 at 6.75 | +12.0; +7.2 at 6.75 | +12.2; +8.9 at 6.75 | +10.0; +5.9 at 6.88 | +8.2; +3.9 at 6.75 | +6.2; +3.7 at 5.75 |
| Walk frame 30, 0.2 to 0.4 | +78.7; +75.0 at 6.50 | +52.7; +42.1 at 6.50 | +57.7; +45.5 at 6.50 | +66.1; +37.2 at 6.75 | +30.8; +23.6 at 5.88 | +23.1; +26.2 at 5.25 |
| 0.4 to 0.6 | +39.0; +36.7 at 6.38 | +22.9; +14.1 at 6.38 | +23.1; +13.6 at 6.00 | +23.9; +13.8 at 6.00 | +19.9; +15.1 at 5.25 | +18.7; +16.0 at 5.25 |
| 0.6 to 0.8 | +75.2; +76.1 at 6.50 | +48.5; +40.7 at 6.38 | +52.7; +43.4 at 6.50 | +60.5; +35.7 at 6.75 | +29.8; +26.8 at 5.88 | +22.7; +23.8 at 5.62 |

`numbers.txt` has every row, with the walls and the ceilings. The border-line fix leaves B's orbit cabin and deck as they are to the last bit, and moves the numbers of the exit cabin and the walk by at most 0.2 levels on the floor.

- B is chosen because it passes by eye in all four scenes and takes less from the volume than C.
- Now and Now + curve fail: a dark line crosses the orbit cabin's floor. The curve alone makes the largest change over 0.5 m larger in most rows, because it is steeper in the middle than the line.
- A fails: both cabins keep a plain band.

Where the numbers and the eye disagree on B:

- At the sides of the orbit cabin's floor, the step is -14 against main's -5, and the largest change -6.0 and -6.4 against -4.0 and -3.9. By eye the floor darkens smoothly toward the side walls, and no line shows, also at three times the contrast.
- In the exit cabin, the largest change is +79.9 against main's +76.0 on the left wall (0.2 to 0.4) and +125.5 against +122.5 on the right wall (0.4 to 0.6, with gaps in the distances). By eye the edge between light and dark on these walls is about as plain as on main, and it lies nearer the camera.

A GPU reset at 04:10:23 fell into the takes of three stills: the exit cabin of B and C, and the orbit cabin of Now. All three were taken again. Now's repeats exactly, and the numbers above come from the new takes.

## Stills, main left, wide right

- Orbit cabin: `pictures/orbitcabin-main-left-wide-right.jpg`
- Exit cabin: `pictures/cabin-main-left-wide-right.jpg`
- Deck: `pictures/deck-main-left-wide-right.jpg`
- Walk, frame 30: `pictures/walk30-main-left-wide-right.jpg`

## Is 8 m safe?

1. The camera's place. The camera stays within 0.5 m of the outer grid's middle, and the last cell centers lie 8.5 m from the middle. So a place up to 8.0 m from the camera has its eight cells. This follows from `GridOrigin`'s code.
2. The read's offset of 0.45 cell along the normal. A surface that leans away from the camera reads past the last centers, and the read clamps there. The outer grid's light before and after a snap is equal within 0.001 up to 7.8 m. It is 1.087 and 1.128 at 7.9 m, and 1.054 and 1.128 at 7.99 m. The volume's weight at these two places is 0.003 and 0.00003.
3. The light of the cells near the border. The table gives the light on the floor over #197's path-traced light (b185f05ff on `issue-197-light-past-the-reach`, `docs/research/issue-197/path-traced-rows.txt`, the orbit cabin without Earth):

| Scene | The volume at 5, 6, 7, 8 m | The map at 5, 6, 7, 8 m |
|---|---|---|
| Orbit cabin, the lamps alone | 0.31, 0.27, 0.24, 0.22 | 0.03, 0.03, 0.03, 0.03 |
| Exit cabin | 1.0, 1.7, 3.1, 6 | 25, 27, 27, 32 |
| Walk, frame 30 | 0.15, 0.15, 0.13, 0.10 | 0.54, 0.53, 0.47, 0.20 |

The orbit cabin's row uses #208's corrected trace (0.0125 to 0.0126 on the floor, `docs/research/issue-208/results/pixel_read.txt` at dab9cdc3c), and its shares are scaled from the first, rounded ones: 0.21, 0.18, 0.17 and 0.16 for the volume and 0.02 for the map. In #197's trace the sun grazed the window sills, so that reference was about 1.4 times too bright (0.0176 to 0.0186).

In the orbit cabin and the walk, the cells near the border give a somewhat smaller share of the traced light than the cells at 5 to 6 m. In the exit cabin they do not keep the ratio: the volume grows too bright toward the border, and the map is still about five times farther off. So the map is the wronger side in the two cabins, and the volume is in the walk. The exit cabin's volume at 8 m is the mean of 7.75 and 8.25 m. The walk's traced distances count from the grid's middle, 0.44 m from the camera. The deck has no traced reference. Against #197's older reference, which holds direct light and one bounce, its volume gives 0.76 and its map 0.83 at 8 m.

## The sky in a closed room

Some reads take the environment through the transmission, and there the weight that no level reads counts as open. With one wide fade for every read, a closed hall took up to 0.499 of the environment by 6.5 m. So only the broad reads fade from 5 m, and only while the border carries the far light. With this rule, the hall takes 0 without the map. With the map, its sharp reflections take 8.3e-8 and its missed rays 0 (`LightVolumeMapFadeTests`).

## The walk and the hand-off

The walk is #189's `walk-126.json` at 4.0428934 stops. The largest step within one frame of each snap of the 1 m grid, and the largest elsewhere with its frame (`docs/research/issue-189/tools/popsnap.py`):

| Film | Region | Snap 7 | 28 | 48 | 68 | 89 | Largest elsewhere |
|---|---|---|---|---|---|---|---|
| Main | end left | 2.65 | 8.74 | 5.81 | 6.15 | 0.84 | 3.05 at 110 |
| | end right | 3.09 | 2.96 | 3.32 | 3.34 | 0.41 | 2.23 at 17 |
| | side left | 0.88 | 2.44 | 1.05 | 1.20 | 0.86 | 7.18 at 63 |
| | side right | 0.81 | 1.28 | 1.12 | 1.01 | 0.42 | 6.74 at 61 |
| | floor | 0.81 | 0.71 | 1.07 | 0.84 | 0.17 | 1.17 at 64 |
| Now | end left | 0.68 | 1.17 | 0.96 | 0.16 | 0.28 | 2.09 at 110 |
| | end right | 0.49 | 0.45 | 0.47 | 0.12 | 0.33 | 4.59 at 123 |
| | side left | 0.55 | 0.55 | 0.35 | 0.89 | 0.85 | 6.80 at 63 |
| | side right | 0.12 | 0.42 | 0.30 | 0.62 | 0.31 | 6.17 at 61 |
| | floor | 0.58 | 0.87 | 0.32 | 0.74 | 0.87 | 3.81 at 123 |
| Wide | end left | 0.37 | 0.85 | 0.94 | 0.69 | 0.39 | 2.08 at 110 |
| | end right | 0.27 | 0.37 | 0.45 | 0.42 | 0.23 | 4.58 at 123 |
| | side left | 0.54 | 0.58 | 0.35 | 0.89 | 0.85 | 6.80 at 63 |
| | side right | 0.19 | 0.42 | 0.30 | 0.62 | 0.31 | 6.17 at 61 |
| | floor | 0.58 | 0.86 | 0.32 | 0.74 | 0.87 | 3.81 at 123 |

The total change around each snap (`../snap-blend/tools/ramp.py`):

| Film | Region | Snap 7 | 28 | 48 | 68 | 89 |
|---|---|---|---|---|---|---|
| Main | end left | -2.73 | -12.53 | -3.28 | -7.50 | -3.26 |
| | end right | -3.28 | -4.28 | -2.19 | -5.57 | -2.06 |
| | side left | -3.78 | 7.74 | 19.24 | -2.10 | -0.69 |
| | side right | -3.43 | 7.42 | 22.83 | -7.09 | -4.80 |
| | floor | -1.57 | -3.62 | 2.26 | 1.61 | 0.07 |
| Now | end left | -1.35 | -10.46 | -6.72 | -4.22 | -10.55 |
| | end right | -11.06 | -10.75 | -6.98 | -2.31 | -2.21 |
| | side left | -6.99 | 7.88 | 15.18 | -2.10 | -3.57 |
| | side right | -11.65 | 3.49 | 14.55 | -7.85 | -4.14 |
| | floor | -3.45 | -5.84 | 1.16 | 8.91 | 4.91 |
| Wide | end left | -0.19 | -7.76 | -3.34 | -2.11 | -9.93 |
| | end right | -5.82 | -4.55 | -1.52 | -2.78 | -2.91 |
| | side left | -7.15 | 7.77 | 15.17 | -2.10 | -3.57 |
| | side right | -12.04 | 3.63 | 14.55 | -7.85 | -4.14 |
| | floor | -3.45 | -5.84 | 1.17 | 8.91 | 4.91 |

These five regions hardly cover the far walls, where the fade is wider. So `tools/twoway.py` looks at 32 × 18 tiles of the whole picture. It counts a tile's step when it is at least 2 levels, and 1.5 levels above the other film's step there within one frame:

| Films | Steps of the first only | Steps of the second only |
|---|---|---|
| Walk, wide and now | 145, largest excess 5.7 at frame 126 | 252, largest excess 17.2 at frame 20 |
| Hand-off, wide and now | 33, largest excess 11.3 at frame 32 | 50, largest excess 6.1 at frame 32 |

So the wide fade removes more steps than it adds, but it adds some.

The map's refresh: a second pair of walks redraws all six faces of the map in every frame, and `tools/refresh.py` takes the difference. The refresh makes 1,106 tile steps of 2 levels or more on the wide film and 1,092 on Now's. The ten largest are the same on both. One new step of the wide film is the refresh. On a far wall, a tile falls by 10.0 levels from frame 81 to 82, and by 3.5 with every face redrawn. On Now it falls by 2.6. The steps at frames 17, 29 and 126 stay with every face redrawn, so the refresh does not cause them.

`pictures/walk-main-left-wide-right.mp4` shows the walk at game speed, 60 frames per second.

## The deck's diffuse step

The indirect diffuse light on the deck's floor row at 7.5 m over the light at 6.5 m (`../split-readout.py`, modes 11 and 13, with the bins of `../floor-series.py`):

| | Main | Now | Wide |
|---|---|---|---|
| 7.5 m over 6.5 m | 1.078 | 1.015 | 1.037 |
| 8 m over 5 m | 1.130 | 1.065 | 1.065 |

Main's and Now's first row repeat the values measured before. The floor's texture is in these numbers. Past 7.5 m, where all three read the map alone, neighboring bins still differ by about 6%.

## Cost

`tools/ab-timing/ab_run.sh`, 5 interleaved runs per tree, 1920 × 1080, aleph (RX 9060 XT), medians in ms:

| Scene | Frame, main / now / wide | Leaving light pass, main / now / wide |
|---|---|---|
| Deck (`temporal-upscale-timing`) | 7.102 / 6.963 / 7.009 | 0.574 / 0.576 / 0.606 |
| Cabin (`ter-kh4g-cabin-timing`) | 8.097 / 8.047 / 8.040 | 1.583 / 1.584 / 1.600 |
| Crowd (`ter-kh4g-crowd-timing`) | 7.115 / 7.059 / 7.064 | 0.434 / 0.437 / 0.451 |

Wide's frame differs from Now's by +0.045, -0.007 and +0.005 ms, and the runs overlap in all three scenes.

The added pixels from 7.5 to 8 m explain the crowd's cost: on 3891db7f1, Now with its line moved out to 8 m costs 0.450 ms there. The first form of the rule took the sharp read's ratio inside the loop over the grids. It cost 0.565 ms in the crowd's leaving light pass, against 0.437. The final form takes the ratio after the loop and gives the same images to the last bit.

## What got worse

- From 5 to 6.5 m, the two cabins take light from the map that is farther from the traced light than the volume's.
- The walk has the new refresh step at frame 82, and the hand-off a larger step at frame 32.
- The deck's diffuse step from 6.5 to 7.5 m grows from 1.015 to 1.037. Main has 1.078.
- The walk's side walls wash pale from about 5.5 m on, and the light slit at the foot of the exit cabin's left wall is longer than on main.

## Tools

`tools/fade_numbers.py` gives the two numbers, and `tools/border.py` the light of the volume and the map along the floor. Both read the position and normal takes of #197, which are not in the repository.
