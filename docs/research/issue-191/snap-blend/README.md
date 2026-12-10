# A blend of the outer grid's lobes across its snaps (#191, criterion 5)

Branch `issue-191-snap-blend-2`, from c2e7c2728. The blend spreads the change at each snap of the outer 1 m grid over 8
frames. It does not remove the change. On the walk, the largest step at each snap is at most main's on every wall, but
the total change around a snap stays the parent's. In 15 of the 25 cells of the table below, that is more than main's.
The blend costs a lag of up to 8 frames in the outer grid's light after each snap.

## The blend

The read takes its light from each cell's filtered lobes (`volume.filtered`: six diffuse and six glossy lobes). After the
second bounce's filter, `volume_snap_blend.comp` runs on the outer grid alone (THE SNAP BLEND):

1. When the outer grid's low cell moved by one cell along any axis since the last frame, a blend of 8 frames starts.
2. In each frame of the blend, each outer cell shows `mix(last, now, 1 / n)`: `last` is the lobe that the last frame
   showed at the same world place, `now` the frame's own lobe, and n the frames of the blend left, this one included. So
   the move is linear, 1/8 of the way at the snap's frame, and the eighth frame shows the new lobes whole.
3. A cell that the last frame's box did not hold, the slab that entered, shows its new lobes at once.
4. A second dispatch stores the lobes that the frame shows. The history is one buffer of 12 lobes per outer cell, 1.07
   MiB, in the volume's buffer between the far lobes and the border taps.

A frame shows its own lobes, and a running blend ends, in these cases:

- The frame resets every history (`FrameHistory.PendingFrame.Reset`): a camera cut, another camera frame, a new output
  size, or the first draw of a still.
- The anchor starts over (THE ANCHOR), as at a change of the camera's physics home.
- The outer grid moved by more than one cell along an axis since the last frame, as at a teleport.
- The frame before stopped before the bounces (the research switches KeepCapture and KeepBins).

A step of the anchor and one move of the home's origin keep the history. Only the read's lobes blend. The field, the finer
grids' borders and the second bounce keep the frame's own light, so the blend does not feed back into the light.

## The cause of the change

When the outer grid snaps, a 1 m slab of cells enters its box and another leaves. The surfaces in the slab that enters
start to send their near light, the light from inside the box with its bounces, and those in the slab that leaves stop. At
snap 28 on 88e5ef48d, the near part of the mean lobe changed by +0.906 in the layer beside the new slab (mean lobe 5.27)
and by -0.730 in the last layer before the slab that left (4.30). The far part changed by at most 0.021.

## The walk

#189's walk (`docs/research/issue-189/scripts/walk-126.json`), main's held exposure of 4.0428934 stops, 127 frames, in
levels of 255. The films are main 3e0aa5bc3, the parent c2e7c2728 (filmed at 11b0bf2b7, which has the same `src`) and the
snap blend at 09fb99895.

The two tables belong together. The step rule compares a frame's change with the changes of the two frames beside it. So it
hardly sees a ramp: the same change over 8 frames gives a small step. Alone, the first table makes the blend look better
than it is. The second table counts the whole change.

The largest step within one frame of each snap, and the largest elsewhere (`docs/research/issue-189/tools/popsnap.py`, with
the regions of `snap-steps/tools/steps.py`):

| Film | Region | Snap 7 | 28 | 48 | 68 | 89 | Largest elsewhere |
|---|---|---|---|---|---|---|---|
| main 3e0aa5bc3 | end left | 2.65 | 8.74 | 5.81 | 6.15 | 0.84 | 3.05 |
| | end right | 3.09 | 2.96 | 3.32 | 3.34 | 0.41 | 2.23 |
| | side left | 0.88 | 2.44 | 1.05 | 1.20 | 0.86 | 7.18 |
| | side right | 0.81 | 1.28 | 1.12 | 1.01 | 0.42 | 6.74 |
| | floor | 0.81 | 0.71 | 1.07 | 0.84 | 0.17 | 1.17 |
| the parent c2e7c2728 | end left | 0.55 | 3.12 | 4.21 | 1.43 | 5.76 | 2.51 |
| | end right | 7.70 | 8.19 | 4.12 | 0.44 | 0.47 | 4.56 |
| | side left | 1.67 | 2.16 | 0.68 | 4.11 | 2.04 | 6.75 |
| | side right | 3.57 | 2.84 | 0.23 | 3.22 | 0.42 | 6.10 |
| | floor | 2.74 | 3.06 | 1.42 | 7.25 | 5.04 | 9.65 |
| the snap blend 09fb99895 | end left | 0.68 | 1.17 | 0.96 | 0.16 | 0.29 | 2.10 |
| | end right | 0.49 | 0.46 | 0.47 | 0.13 | 0.33 | 4.56 |
| | side left | 0.55 | 0.54 | 0.35 | 0.88 | 0.86 | 6.74 |
| | side right | 0.12 | 0.41 | 0.30 | 0.62 | 0.31 | 6.10 |
| | floor | 0.58 | 0.87 | 0.32 | 0.73 | 0.81 | 3.95 |

The total change around each snap ([tools/ramp.py](tools/ramp.py)): the region's change from frame f - 1 to frame f + 9 for
a snap at frame f, less the drift of the 5 frames before and the 5 frames after:

| Film | Region | Snap 7 | 28 | 48 | 68 | 89 |
|---|---|---|---|---|---|---|
| main 3e0aa5bc3 | end left | -2.73 | -12.53 | -3.28 | -7.50 | -3.26 |
| | end right | -3.28 | -4.28 | -2.19 | -5.57 | -2.06 |
| | side left | -3.78 | 7.74 | 19.24 | -2.10 | -0.69 |
| | side right | -3.43 | 7.42 | 22.83 | -7.09 | -4.80 |
| | floor | -1.57 | -3.62 | 2.26 | 1.61 | 0.07 |
| the parent c2e7c2728 | end left | -2.09 | -10.68 | -7.42 | -5.41 | -12.26 |
| | end right | -11.40 | -11.16 | -7.39 | -2.79 | -2.83 |
| | side left | -7.23 | 7.78 | 14.96 | -0.91 | -3.87 |
| | side right | -12.33 | 3.31 | 14.27 | -7.37 | -4.28 |
| | floor | -4.18 | -6.85 | 0.47 | 11.24 | 4.16 |
| the snap blend 09fb99895 | end left | -1.34 | -10.36 | -6.72 | -4.18 | -10.66 |
| | end right | -11.06 | -10.72 | -6.99 | -2.30 | -2.21 |
| | side left | -6.97 | 7.97 | 15.13 | -1.81 | -3.72 |
| | side right | -11.65 | 3.56 | 14.52 | -7.68 | -4.14 |
| | floor | -3.45 | -5.81 | 1.16 | 9.86 | 4.59 |

- The step: no wall steps more than main's at the same snap. The floor stays under main's largest snap step (1.07) at every
  snap, but at snaps 28 and 89 it steps more than main does there (0.87 against 0.71, and 0.81 against 0.17).
- The total change: the blend's is within 1.6 levels of the parent's in every cell. The total also holds what else changes
  in those 10 frames, such as the view along the side walls, so it is not the snap's change alone.
- Elsewhere: the walk also snaps along y, between frames 71 and 72, 3 frames into the blend of snap 68. So a second blend
  starts inside the first and runs to frame 79. It also smooths the parent's floor steps in those frames, which is why the
  floor's largest step elsewhere falls from 9.65 (frame 77) to 3.95 (frame 81, the parent's own). That snap also lies inside
  the 10 frames of snap 68's total, and the second blend ends after them.

## The lag

- After each outer snap, the outer grid's light at a place is up to 8 frames (133 ms at 60 fps) behind. Outside those
  8 frames there is no lag at all.
- On the walk, the outer grid snaps about every 20 frames, so about 40% of the frames blend.
- A camera that crosses one outer cell (1 m) in fewer than 8 frames, above 7.5 m/s at 60 fps along one axis, starts a new
  blend before the last one ends. Its shown lobes then trail the new ones for as long as it moves at that speed. No frame
  of a snap moves a lobe by more than 1/8 of the way to its new value. Snaps along two axes can overlap at any speed, as on
  the walk at frame 72.
- Above 60 m/s at 60 fps, the grid moves by more than one cell per frame, and each frame shows its own lobes.

## A step of the anchor

The anchor steps when the eye stands more than 16 m from it along an axis, so about once per 16 m of a straight path. The
first version of the blend (40082b3b6) dropped its history there. The step along an axis comes half a cell after the outer
grid's snap at 15.5 m. So a camera above 3.75 m/s at 60 fps, or one that snapped along another axis up to 7 frames earlier,
got there with a blend running, and the rest of the change came in one frame. In the test's room, 3 frames after the snap,
a lobe popped by 2.53, against a brightest lobe of 7.96. A snap along another axis in the same frame popped whole (6.85
more than the blend's first step). Now the pass renames the history's cells at a step, and the error is at most 1.2e-7.

## Criteria 1 and 3

A still shows the frame's own lobes, because its first draw resets every history. So the blend does not change criteria 1
and 3. The stills of 40082b3b6 were bit-identical to those of its parent 88e5ef48d on the deck and in the cabin. The stills
were not taken again on this branch.

## Tests

`LightVolumeSnapBlendTests` (21 cases) reads the outer grid's lobes in a lit room:

| Behavior | Result on 40082b3b6 |
|---|---|
| The snap's frame shows 1/8 of the new lobes, the entering cells show theirs whole, and the blend ends after 8 frames | pass |
| A second snap during a blend, along z again, along x, along y and back along z, starts from the lobes shown | pass |
| A teleport of 3 m and a change of home start no blend and end a running one | pass |
| A camera cut of 2 cm across a snap, another camera frame and a still start no blend | fail, by 6.85 |
| The same three end a running blend | fail, by 3.92 |
| A running blend goes on across a step of the anchor | fail, by 2.53 |
| A snap in the frame of an anchor step blends | fail, by 6.85 |
| A running blend goes on across a recenter of the home | not run there |

Mutants (`tools/mutate.py`), 15 of 17 killed:

| Change | Result |
|---|---|
| The blend ignores the reset; a jump of 3 cells keeps the history; a new home keeps it; a frame without history goes on with a running blend | killed (4) |
| An anchor step along x, y or z does not rename the history | killed (3) |
| A second snap does not start a whole blend; a snap shows the new lobes at once; each frame takes 1/8 of the rest | killed (3) |
| The history ignores a move along x, y or z, or moves the wrong way; an entering cell takes its neighbor's history | killed (5) |
| A frame that stops after the capture, or after the bins, keeps the history | survived (2) |

The two survivors are a judgment call: only tests and research dumps stop a frame there, and no game frame does.

## Cost

`tools/ab-timing/ab_run.sh`, 5 interleaved runs of each tree, exports of 88e5ef48d and 40082b3b6, medians in ms. It was not
measured again on this branch, which adds no dispatch and no memory:

| Script | Light volume pass, 88e5ef48d | Light volume pass, blend | GPU frame, 88e5ef48d | GPU frame, blend |
|---|---|---|---|---|
| temporal-upscale-timing (deck) | 0.963 | 0.968 (+0.006) | 6.936 | 6.918 (-0.018, within the noise) |
| ter-kh4g-cabin-timing | 1.382 | 1.385 (+0.002) | 8.015 | 8.005 (-0.010, within the noise) |
| ter-kh4g-crowd-timing | 1.104 | 1.112 (+0.008) | 7.065 | 7.072 (+0.007, within the noise) |

The store runs in every frame. The blend itself runs only in the 8 frames after an outer snap. The history takes 1,119,744
bytes (1.07 MiB).

## Files

- [pictures/walk-main-left-snapblend-right.mp4](pictures/walk-main-left-snapblend-right.mp4): the walk at game speed
  (one tick per frame, 60 fps), main left, the snap blend at 40082b3b6 right.
- [pictures/snap28-frames28-29-main-top-snapblend-bottom.jpg](pictures/snap28-frames28-29-main-top-snapblend-bottom.jpg):
  frames 28 and 29, main on top, the snap blend at 40082b3b6 below.
- [tools/ramp.py](tools/ramp.py): the total change around each snap, per region and film.
