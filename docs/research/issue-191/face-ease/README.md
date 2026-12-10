# The border's far light eases to a redrawn face (#191)

**Result: one redrawn face of the far store no longer steps the near surfaces.** In the hand-off film, the floor's mean rose by a step of 5.02 levels into frame 63, and that step is gone. The tile steps over main fall from 859 to 223. The light volume pass gets about 0.028 ms cheaper. The price is a lag: the far light reaches a new capture over one turn of the faces, 24 draws in both films.

Names in this file:

- Main = 3e0aa5bc3.
- Now = the branch before the change: 43690ec80, with the movers' bundle. The controls and the first films used c2fd558e8, and the text says where.
- Eased = the change merged with the same base: 600a68560 on 43690ec80, and 4dba3e636 on c2fd558e8.
- Every face = now on c2fd558e8, with one line of `EnvironmentFaces.RefreshesAll` changed so that every draw captures all six faces of every map. It shows the light without any age of the faces.
- A turn = the draws in which each face of each served map is captured once, ⌈6M / F⌉ for M maps and F faces per draw.
- Levels are display levels of 255 (Rec. 709 luma). A step is the change into a frame less the mean change of the frames beside it.

`ARCHITECTURE.md`, "The border", describes the rule (The faces' parts). The code is THE FACES' PARTS in `volume.glsl` and THE EASE OF A REDRAWN FACE in `face_ease.glsl`.

## Why one part per face

The border kept no state and summed the far store in every frame, so a new face reached the lobes whole. The map's irradiance already had the right rule: one part per face, which moves to its new capture over one turn. The border now follows the same rule from the same shader file and the same blend length.

Each part stores its target. Without the target, the pass would have to sum all faces again in every draw. With it, the pass sums only the captured faces, and that makes it cheaper.

Can anything else change a part between the captures of its face? The far store itself changes only with a capture. The stars' mean does not come from the store. It depends on the width of a star, which follows the render scale and the field of view, and on the root's axes. It now goes into the target at the capture. So a change of these reaches the stars' far light with the faces, after at most about two turns.

## Tests

`FarBorderEaseTests` was written first. Seven of its eight cases failed before the change, because the lobes took the whole step in the first draw. The eighth, the world at rest, passed before and after, as a guard. `FaceEaseTests` fails when the signed difference of the draw numbers is replaced by an unsigned comparison.

No test covers a frame that throws before its submission. The ease has no state on the CPU, so such a frame has nothing to undo.

## Stills

The last capture of 90, now against eased, 1920 × 1080:

| Still | Pixels that differ | Largest difference |
|---|---|---|
| Orbit cabin | 1 | 1 level |
| Exit cabin | 2 | 1 level |
| Deck | 0 | 0 |

The order of the float sums causes these pixels. On c2fd558e8 the orbit cabin had 6 such pixels. A control that sums every face in every draw without any ease had the same 6 against now, and none against eased.

The first capture of a run is different. A still draws 33 times, and its first draw takes every face. From the second capture on, the far store's surfaces also take the light of the eye's surroundings. That light now eases in, which needs up to two turns. So the first still of a run is farther from the settled picture than before. The table gives the mean difference between the settled still and a still of one capture:

| Still | Now | Eased | Exposure of the first capture, now / eased |
|---|---|---|---|
| Orbit cabin | 0.007 | 0.036 | 4.1058 / 4.1084 stops |
| Exit cabin | 0.15 | 0.41 | -0.0161 / -0.0147 stops |
| Deck | 0.021 | 0.025 | equal |

The differences are levels, averaged over the pixels and the three channels. From the second capture on, the exposures agree. The cause follows from the draw counts and the rule of the surroundings. No control tested it.

## The hand-off

`pictures/handoff-62-63.png` shows frames 62 and 63 of main, now and eased. `pictures/handoff-now-left-eased-right.mp4` shows the film at game speed, 60 frames per second.

| Film | Floor's mean, frames 61 to 65 | Largest steps of the floor's mean (into frame) |
|---|---|---|
| Main | 5.6 5.9 6.0 6.4 6.7 | 6.75 (178), -3.44 (177), -1.70 (162), 1.09 (161) |
| Now | 19.9 20.0 25.3 25.8 26.1 | 6.65 (178), **5.02 (63)**, -3.21 (177), -2.69 (62), -2.33 (64) |
| Eased | 18.2 18.5 18.9 19.5 20.0 | 6.67 (178), -3.24 (177), -1.80 (162), 1.19 (161) |

The floor's mean is the mean of the four lowest rows of 32 × 18 tiles. The steps left at 161 to 178 are on main too.

The tile steps (`tools/floor.py`) count a tile's step of at least 2 levels that is 1.5 levels above the other film's step there within one frame. The script's frames 61 to 63 are the steps into frames 62 to 64:

| Films | Steps of the first only | In frames 61 to 63 |
|---|---|---|
| Now over main | 859 | 477 |
| Eased over main | 223 | 1 |
| Main over now | 378 | 15 |
| Main over eased | 360 | 1 |
| Now over eased | 607 | 472 |
| Eased over now | 29, largest excess 4.0 at frame 10 | 11 |

On c2fd558e8, now had 1,252 steps over main and eased 619. Main had 374 over now and 353 over eased.

## The walk

The walk is #189's `walk-126.json` at 4.0428934 stops, 1280 × 720. The largest step within one frame of each snap of the 1 m grid, and the largest elsewhere with its frame (`docs/research/issue-189/tools/popsnap.py`):

| Film | Region | Snap 7 | 28 | 48 | 68 | 89 | Largest elsewhere |
|---|---|---|---|---|---|---|---|
| Main | end left | 2.65 | 8.74 | 5.81 | 6.15 | 0.84 | 3.05 at 110 |
| | end right | 3.09 | 2.96 | 3.32 | 3.34 | 0.41 | 2.23 at 17 |
| | side left | 0.88 | 2.44 | 1.05 | 1.20 | 0.86 | 7.18 at 63 |
| | side right | 0.81 | 1.28 | 1.12 | 1.01 | 0.42 | 6.74 at 61 |
| | floor | 0.81 | 0.71 | 1.07 | 0.84 | 0.17 | 1.17 at 64 |
| Now | end left | 0.37 | 0.86 | 0.92 | 0.69 | 0.39 | 2.08 at 110 |
| | end right | 0.27 | 0.37 | 0.45 | 0.42 | 0.23 | 1.51 at 62 |
| | side left | 0.54 | 0.58 | 0.36 | 0.81 | 0.70 | 6.23 at 63 |
| | side right | 0.19 | 0.42 | 0.33 | 0.53 | 0.33 | 6.16 at 61 |
| | floor | 0.15 | 0.41 | 0.49 | 0.50 | 0.32 | 1.05 at 121 |
| Eased | end left | 0.37 | 0.87 | 0.92 | 0.72 | 0.36 | 2.05 at 110 |
| | end right | 0.27 | 0.37 | 0.45 | 0.41 | 0.21 | 0.99 at 34 |
| | side left | 0.54 | 0.56 | 0.35 | 0.84 | 0.46 | **6.58 at 63** |
| | side right | 0.19 | 0.40 | 0.33 | 0.53 | **0.45** | 5.72 at 61 |
| | floor | 0.16 | 0.41 | 0.50 | 0.51 | 0.31 | 1.05 at 121 |

The total change around each snap (`../snap-blend/tools/ramp.py`):

| Film | Region | Snap 7 | 28 | 48 | 68 | 89 |
|---|---|---|---|---|---|---|
| Main | end left | -2.73 | -12.53 | -3.28 | -7.50 | -3.26 |
| | end right | -3.28 | -4.28 | -2.19 | -5.57 | -2.06 |
| | side left | -3.78 | 7.74 | 19.24 | -2.10 | -0.69 |
| | side right | -3.43 | 7.42 | 22.83 | -7.09 | -4.80 |
| | floor | -1.57 | -3.62 | 2.26 | 1.61 | 0.07 |
| Now | end left | -0.18 | -7.79 | -3.37 | -1.95 | -9.92 |
| | end right | -5.82 | -4.59 | -1.44 | -2.62 | -2.75 |
| | side left | -5.81 | 7.76 | 15.31 | -1.59 | -3.05 |
| | side right | -11.56 | 3.68 | 14.75 | -7.37 | -3.34 |
| | floor | -5.39 | -7.08 | 1.03 | 6.53 | 3.99 |
| Eased | end left | -0.51 | -7.60 | -3.24 | 0.47 | -7.52 |
| | end right | -6.05 | -4.45 | -1.39 | -0.42 | -0.95 |
| | side left | -6.57 | 8.38 | 15.37 | -0.02 | -1.28 |
| | side right | -12.03 | 3.98 | 14.69 | -6.24 | -2.35 |
| | floor | -5.92 | -8.43 | 0.26 | 7.38 | 3.49 |

The tile steps over the whole picture (`../wide-fade/tools/twoway.py`):

| Films | Steps of the first only | Steps of the second only |
|---|---|---|
| Eased and now | 35, largest excess 3.9 at frame 62 | 152, largest excess 32.2 at frame 82 |
| Eased and main | 1,092 | 1,960 |
| Now and main | 1,235 | 1,983 |

### The steps that are larger than now

The film with every face redrawn shows the cause. Where a step of eased is larger than now's, the light itself changes there, and now's late face happened to hide a part of the change. The control ran on c2fd558e8, so the table gives that base's numbers, with the sign of the step:

| Region, frame | Main | Now | Every face | Eased |
|---|---|---|---|---|
| Side left, 62 | -4.32 | -2.89 | -3.71 | -3.93 |
| Side left, 63 | 7.18 | 6.80 | 6.90 | 7.08 |
| Floor, 14 | -1.08 | -2.29 | -2.60 | -2.62 |
| Floor, 62 | -0.48 | -1.12 | -1.44 | -1.37 |

At the side right near snap 89, the light falls unevenly from frame 85 to 89: by 0.50, 0.98, 0.58 and 0.92 levels with every face, and by 0.53, 0.83, 0.36 and 0.85 on eased. On now a redrawn face fills the fall at frame 87, and the wall rises by 0.11. Main falls by 0.59, 1.37, 0.54 and 1.30.

The floor's step at frame 40 was 2.08 on now, 2.13 with every face and 2.29 on eased. So every face explains only a part of it. With the movers' bundle, eased has 0.69 there.

## The lag

Both films serve 4 maps at one face per draw, so a turn is 24 draws, 0.4 s at 60 frames per second. The hand-off's run starts with 3 maps, a turn of 18 draws, and refreshes every face when the fourth map enters, before the part discussed here.

A face waits up to one turn for its capture, as before, and then takes one turn to reach it. The floor's mean in the hand-off:

| Frame | Now | Eased | Every face (c2fd558e8) |
|---|---|---|---|
| 56 | 17.5 | 16.1 | 23.8 |
| 64 | 25.8 | 19.5 | 26.0 |
| 72 | 26.9 | 22.2 | 27.4 |
| 80 | 27.8 | 26.1 | 28.2 |
| 88 | 30.1 | 28.4 | 29.4 |
| 96 | 32.6 | 32.0 | 31.4 |
| 104 | 35.4 | 35.3 | 34.4 |

In the walk, eased differs from now by at most 2.61 levels in the five regions (end left, frame 68).

Frames of both films on c2fd558e8, side by side and as a difference from every face at eight times the contrast, show no trail. The lag darkens whole surfaces evenly, and no outline of an earlier place of the person or the camera shows. This was a check of single frames. Nobody has judged the video at game speed yet.

## Cost

`tools/ab-timing/ab_run.sh`, 5 interleaved runs per tree, 1920 × 1080, aleph (RX 9060 XT), medians in ms. The border step comes from a second set of runs with `--step-timestamps on`:

| Scene | Frame, now / eased | Light volume pass, now / eased | Border step, now / eased |
|---|---|---|---|
| Deck (`temporal-upscale-timing`) | 7.077 / 7.070 | 1.037 / 1.010 | 0.049 / 0.031 |
| Cabin (`ter-kh4g-cabin-timing`) | 8.256 / 8.265 | 1.621 / 1.593 | 0.045 / 0.022 |
| Crowd (`ter-kh4g-crowd-timing`) | 7.169 / 7.139 | 1.198 / 1.170 | 0.044 / 0.036 |

- The border step is cheaper in every run of every scene. The light volume pass is cheaper in every run of the crowd, and its runs overlap on the deck and in the cabin.
- The frame's change is within the noise on the deck, in the cabin and in the crowd.
- Some runs on the deck were slow on both sides, up to 9.9 ms per frame, probably from the GPU's clock. The clock was not recorded, because `ab_run.sh` found no sensor. In the deck's runs with step stamps, the whole frame is too noisy to compare.
- The parts take 18,432 bytes. The volume's buffer takes 65,927,456 bytes.

## What got worse

- The far light lags by up to one more turn. In the hand-off the floor is up to 6.4 levels darker than now, right after the step that is gone.
- The first still of a run is farther from the settled picture, by 0.41 levels against 0.15 in the exit cabin.
- The walk's left side wall steps by 3.70 and 6.58 levels into frames 62 and 63, against 2.61 and 6.23. Main has 4.32 and 7.18.
- A change of the render scale or a turn of the root reaches the stars' part of the far light later.

## Tools

`tools/floor.py` gives the floor's numbers and the tile steps, and `tools/pictures.py` the picture of frames 62 and 63.
