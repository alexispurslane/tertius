# The final head (#191): criteria 2, 5, 7 and 9, the films and the suites

**Result: by eye, the band past the light volume's reach is no plainer than on main in any of the four scenes.** At the walk's snaps, 19 of the 20 wall steps are at most main's. The other one is 0.45 levels against 0.42, and the snap does not cause it.

- Main = 3e0aa5bc3. New = 0c0dd3fa6, the head with the loose movers.
- The last engine commit is b4bea8635. Its three stills, 127 walk frames and 180 hand-off frames are identical to those of 0c0dd3fa6, pixel by pixel. So the pictures, films and tables here stand for it too.
- `criteria.md` has criteria 1, 3 and 6, and the parts of criterion 7.
- Levels are display levels of 255 (Rec. 709 luma).
- Main is on the left in each picture.
- The cabins and the deck are the last of 90 captures, each at its own settled exposure. The walk is held at 4.0428934 stops.

| Still | Main's exposure, stops | New's exposure, stops |
|---|---|---|
| Exit cabin (`cabin.jpg`) | 0.194 | -0.016 |
| Orbit cabin (`orbitcabin.jpg`) | 4.209 | 4.105 |
| Deck (`deck.jpg`) | -3.138 | -3.166 |
| Walk, frame 30 (`walk30.jpg`) | 4.043 | 4.043 |

## The band on the floor

Each cell gives two numbers of `../wide-fade/tools/fade_numbers.py`. The first is the level at 7.5 to 8 m minus the level at 6 to 6.5 m. The second is the largest change over any 0.5 m between 4 and 9 m, and the distance where it starts. A dash means too few floor pixels.

| Scene, part of the width | Main | New |
|---|---|---|
| Orbit cabin, 0 to 0.2 | -5.2; -4.0 at 8.25 | **-14.1; -6.0 at 6.25** |
| 0.2 to 0.4 | +5.7; +3.0 at 6.38 | -3.0; -2.1 at 6.12 |
| 0.4 to 0.6 | +11.2; +5.0 at 6.38 | +4.1; +3.7 at 7.50 |
| 0.6 to 0.8 | +6.0; +3.0 at 6.38 | -3.0; -2.0 at 6.12 |
| 0.8 to 1 | -5.2; -3.9 at 7.38 | **-14.1; -6.0 at 6.50** |
| Exit cabin, 0 to 0.2 | -; +5.4 at 4.50 | **-; +11.2 at 4.88** |
| 0.2 to 0.4 | +107.9; +63.1 at 6.50 | +67.8; +47.8 at 5.25 |
| 0.4 to 0.6 | +93.9; +52.6 at 6.50 | +57.2; +42.5 at 5.38 |
| 0.6 to 0.8 | -; -10.0 at 5.62 | **-; +40.2 at 5.38** |
| Deck, 0 to 0.2 | +26.8; +13.0 at 6.62 | +18.8; +8.0 at 6.50 |
| 0.2 to 0.4 | +23.0; +11.9 at 6.62 | +15.1; +6.9 at 6.50 |
| 0.4 to 0.6 | +17.7; +9.8 at 6.62 | +10.3; +4.3 at 6.62 |
| 0.6 to 0.8 | +12.2; +7.0 at 6.62 | +8.9; +4.0 at 6.75 |
| 0.8 to 1 | +9.9; +6.0 at 6.75 | +8.2; +3.9 at 6.75 |
| Walk, 0.2 to 0.4 | +78.7; +75.0 at 6.50 | +31.4; +24.1 at 5.62 |
| 0.4 to 0.6 | +39.0; +36.7 at 6.38 | +20.5; +15.1 at 5.25 |
| 0.6 to 0.8 | +75.2; +76.1 at 6.50 | +29.8; +26.7 at 5.62 |

The bold cells are larger than main's. At the orbit cabin's sides, the fall is spread over 3 m and no edge shows. In the exit cabin, the two outer parts of the floor have gaps, because the case, the rails and the walls hide floor there.

The white line at the foot of the walk's right wall is plainer than on main. It is #206.

## The steps at the snaps

The largest step within one frame of each 1 m snap (`../../issue-189/tools/popsnap.py`), and the largest step elsewhere:

| Film | Region | 7 | 28 | 48 | 68 | 89 | Elsewhere |
|---|---|---:|---:|---:|---:|---:|---:|
| Main | End left | 2.65 | 8.74 | 5.81 | 6.15 | 0.84 | 3.05 |
| | End right | 3.09 | 2.96 | 3.32 | 3.34 | 0.41 | 2.23 |
| | Side left | 0.88 | 2.44 | 1.05 | 1.20 | 0.86 | 7.18 |
| | Side right | 0.81 | 1.28 | 1.12 | 1.01 | 0.42 | 6.74 |
| | Floor | 0.81 | 0.71 | 1.07 | 0.84 | 0.17 | 1.17 |
| New | End left | 0.37 | 0.87 | 0.92 | 0.72 | 0.36 | 2.05 |
| | End right | 0.27 | 0.37 | 0.45 | 0.41 | 0.21 | 0.99 |
| | Side left | 0.54 | 0.56 | 0.35 | 0.85 | 0.47 | 6.58 |
| | Side right | 0.19 | 0.40 | 0.33 | 0.53 | **0.45** | 5.72 |
| | Floor | 0.16 | 0.40 | 0.50 | 0.51 | **0.31** | 1.05 |

The right side wall's level falls unevenly from frame 86 on, before the snap, in both films. The steps into frames 87 and 88 are 0.75 and 0.68 levels, and 0.80 and 0.80 on main. The step of 0.45 into frame 89 is the end of that fall. `../face-ease/README.md` shows the same fall with every face redrawn in every frame.

## The total change around the snaps

The change from one frame before the snap to nine frames after it, less the drift (`../snap-blend/tools/ramp.py`). In 11 of the 25 cells it is larger than main's, and 4 of them are on the floor.

| Film | Region | 7 | 28 | 48 | 68 | 89 |
|---|---|---:|---:|---:|---:|---:|
| Main | End left | -2.73 | -12.53 | -3.28 | -7.50 | -3.26 |
| | End right | -3.28 | -4.28 | -2.19 | -5.57 | -2.06 |
| | Side left | -3.78 | 7.74 | 19.24 | -2.10 | -0.69 |
| | Side right | -3.43 | 7.42 | 22.83 | -7.09 | -4.80 |
| | Floor | -1.57 | -3.62 | 2.26 | 1.61 | 0.07 |
| New | End left | -0.52 | -7.55 | -3.24 | 0.47 | **-7.52** |
| | End right | **-6.05** | **-4.45** | -1.39 | -0.42 | -0.95 |
| | Side left | **-6.58** | **8.35** | 15.37 | 0.14 | **-1.27** |
| | Side right | **-12.04** | 3.98 | 14.69 | -6.24 | -2.35 |
| | Floor | **-5.92** | **-8.43** | 0.26 | **7.38** | **3.49** |

## The films

Main is on the left and new on the right, at 60 frames per second, one tick per frame.

- `walk-main-left-new-right.mp4`: #189's walk, held at 4.0428934 stops, 127 frames.
- `handoff-main-left-new-right.mp4`: the hand-off outdoors, held at -6.221 stops, 180 frames.

## The closed halls (criterion 2)

#189 measured its closed rooms on a prototype. This is the same measurement on b4bea8635 (`tools/ClosedRoomFarLightResearch.cs.txt`, values in `closed-halls.txt`). The transmission is the share of a direction that no surface blocks, from 0 to 1. Each value is the largest over all 32 directions and all cells that lie wholly inside the room.

| Room | 0.25 m grid | 0.5 m grid | 1 m grid |
|---|---:|---:|---:|
| 2.4 × 2.2 × 8 m | 0 | 0 | 0 |
| The same, shifted by 0.125 m | 0 | 0 | 0 |
| The same, turned by 45° | 0 | 0 | 0 |
| 12 m hall | 0 | 0 | 0 |
| 12 m hall, turned by 30° | 0 | 0 | 0 |
| 16.6 m hall, walls in the outer grid's last cell | 0 | 0 | 0 |
| Control: 2.4 × 2.2 × 8 m with an open end | 0.86 | 1 | 1 |

In each of these rooms, the walls lie inside the outer grid. A closed room that crosses the outer grid's border still takes sky light, as on main (#202).

## The GPU time

Main against b4bea8635 on aleph (RX 9060 XT, RADV), at a render scale of 2/3. Each value is the median of 5 interleaved runs, in ms. The range of the 5 runs is in brackets. The frame is the GPU frame span without the capture pass.

| Scene | Light volume pass, main | New | Difference | Accepted |
|---|---|---|---:|---:|
| Deck | 0.994 [0.989, 0.996] | 0.999 [0.985, 1.014] | +0.005, inside the spread | none set |
| Cabin | 1.460 [1.446, 1.464] | 1.641 [1.634, 1.648] | **+0.182** | 0.179 |
| Crowd | 1.147 [1.144, 1.147] | 1.173 [1.171, 1.173] | +0.026 | 0.053 |

| Scene | Frame, main | New | Difference |
|---|---|---|---:|
| Deck | 7.076 [7.010, 7.101] | 7.022 [6.954, 7.052] | -0.054, inside the spread |
| Cabin | 8.120 [8.086, 8.196] | 8.253 [8.233, 8.300] | +0.133 |
| Crowd | 7.117 [7.108, 7.122] | 7.145 [7.140, 7.148] | +0.029 |

- The cabin's pass is 0.003 ms over the accepted value. When the cost was accepted, the pass took 1.643 ms, and main took 1.464 ms. So the new pass did not get slower, and the difference comes from main's time. Main's own runs spread by 0.019 ms.
- Every frame stays inside the budget of 8.6 ms.
- The cabin and the crowd take more time than on main. The deck shows no difference.
- These are the values of a second set. The first set had outliers, on main too: two of main's cabin runs had a frame of about 12 ms. Their cause is unknown. The first set's medians give +0.170 ms for the cabin's pass and +0.027 ms for the crowd's. `timings-main.txt` has both sets.

`criteria.md` has the cost of the far store's extra output and the saving of the removed exceptions.

## The suites

All nine test projects on bc21050a9, whose engine code is that of b4bea8635. Each cell gives the tests and the failures.

| Project | Checked | Release |
|---|---:|---:|
| Core | 1217, 0 | 1185, 0 |
| Simulation | 2090, 0 | 2107, 0 |
| Physics | 1506, 0 | 1507, 0 |
| Rendering | 4679, 0 | 4678, 0 |
| Host | 2237, **4** | 2237, **4** |
| Assets | 65, 0 | 65, 0 |
| Unions | 59, 0 | 59, 0 |
| Style | 276, 0 | 276, 0 |
| Slop | 603, 0 | 603, 0 |

The counts include skipped tests: 10 in Physics, 18 in Rendering and 14 in Host.

The four failures are those of #139. They fail on main too, in Checked and in Release, with the same messages. `host-failures-main.txt` holds main's messages.
