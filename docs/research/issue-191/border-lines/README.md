# Lines along the grids' borders (#191)

Branch `issue-191-border-lines`, from 17fa3e53d ("before"). On #189's walk, a patch of floor flickered by 5 to 8 levels of
255 over frames 74 to 88. No surface changed there. The cause was four lines of one 1 m cell that run exactly along a border
of the finer grids' cells. Their places went through meters from the eye, rounded to floats, so they fell on one side of
the border in one frame and on the other side in the next.

## The rules

1. Exact places. The volume's own passes keep a place in cells of a grid, and `placeIn` takes it to another grid by a whole
   number of the finer grid's cells. A line then lies at the same place in every frame.
2. Both sides of a border. A line along a finer border belongs to neither side, so `finerPlanesBlock` tests the lines
   1/1024 of a finer cell to each side: 2 lines, or 4 where the line keeps two coordinates. One side that is known to be
   open opens the line. A side outside the finer box, or through a finer cell that dropped bins, is not known.
3. The cells around a line's end. Every hand-over line ends at the center of a coarser cell, a corner of eight of its own
   cells. `planeSegmentPass` now asks the cells around that corner when the line's last cell holds a plane. It still stops
   at the face of the grid's box.

Rule 3 became necessary with rule 1. Before, the rounding carried a line past the corner in some frames, and it met the
cells there. With exact places alone it never did. Two hand-over lines of the 0.5 m grid, of cells (6,11,0) and (9,11,0),
then passed the ceiling in every frame from 74 on. A film with these two taps forced shut had no jump on the walls.

| Wall at the picture's edge, frames 73 to 78 | Right | Left |
|---|---|---|
| Before | 163 157 211 166 206 181 | 147 192 186 182 176 167 |
| Rules 1 and 2 | 163 213 212 209 207 207 | as before until frame 78 |
| Rules 1 to 3 | 163 157 161 166 173 181 | 147 130 120 122 121 120 |

## The walk

`docs/research/issue-189/scripts/walk-126.json` at the held exposure of 4.0428934 stops. The steps are those of
`snap-steps/tools/steps.py`. `steps.txt` has every region. The floor, in levels of 255:

| Film | 7 | 28 | 48 | 68 | 89 | Largest elsewhere |
|---|---:|---:|---:|---:|---:|---|
| Main | 0.81 | 0.71 | 1.07 | 0.84 | 0.17 | 1.17 at 64 |
| Before | 0.58 | 0.87 | 0.32 | 0.73 | 0.81 | 3.95 at 81 |
| After | 0.58 | 0.87 | 0.32 | 0.74 | 0.87 | 3.81 at 123 |
| Before, blend off | 2.74 | 3.06 | 1.42 | 7.25 | 5.04 | 9.65 at 77 |
| After, blend off | 2.73 | 3.06 | 1.42 | 7.25 | 5.10 | 8.22 at 77 |
| Before, no movers | 0.71 | 0.22 | 0.53 | 0.57 | 0.54 | 1.58 at 81 |
| After, no movers | 0.71 | 0.22 | 0.53 | 0.57 | 0.56 | 0.96 at 38 |
| Before, no movers, blend off | 4.03 | 3.37 | 2.15 | 6.42 | 1.81 | 2.52 at 73 |
| After, no movers, blend off | 4.02 | 3.38 | 2.15 | 6.41 | 1.83 | 0.96 at 38 |

With the movers, the floor's largest step stays near 3.8, at frames 77, 78 and 123. Without them it falls to 0.96, so the
rest comes from the movers.

## Real surfaces on the changed lines

`tools/raycast-changed-taps.py` casts each changed line against the scene's triangles, over 10 frames without movers.

| After against before | A surface crosses it | No surface crosses it |
|---|---:|---:|
| Opened, 1 m grid, inside the grid | 0 | 72 |
| Opened, border and hand-over taps | 12 | 95 |
| Closed, border and hand-over taps | 6 | 126 |

The border and hand-over lines had errors of both kinds before: over 11 frames, 1,128 of the 62,290 crossed lines of the two
finer grids were open. This change does not remove them.

## Cost

aleph, 5 interleaved runs, medians in ms. The frame is the GPU frame span without the capture pass.

| Script | Frame, main | Frame, before | Frame, after | Light volume, before | Light volume, after |
|---|---:|---:|---:|---:|---:|
| temporal-upscale-timing | 7.112 | 6.981 | 6.976 | 1.006 | 0.986 |
| ter-kh4g-cabin-timing | 8.144 | 8.061 | 8.103 | 1.447 | 1.440 |
| ter-kh4g-crowd-timing | 7.130 | 7.080 | 7.057 | 1.117 | 1.089 |

On every script, the runs of the frame before and after overlap.

## Other variants

- Rule 3 without its two limits closed 110 crossed lines of the outer grid at the box's face, and 31 free ones. It also
  raised the steps at the snaps at 68 and 89: with the blend off, the right end wall went from 0.44 to 3.07 at frame 68.
  So the walk stops at the face, and those lines stay open as before.
- The exact conversion in each read of a sweep cost 0.04 ms against before. The sweep now takes its grid's place in the
  parent grid once per work group, and costs less than before.

## Pictures

- `pictures/walk-before-left-after-right.mp4`: the walk at game speed.
- `pictures/patch-as-built.jpg` and `pictures/patch-off-nm.jpg`: the floor patch, frames 73 to 78, and its level by frame.
- `pictures/edge.jpg`: the walls at the picture's edges, frames 72 to 81.
- `pictures/cabin-before-after-diff.jpg`: the held cabin still, before, after and the change times 25.

The ray casts read dumps of the volume's buffer from a patched demo, which is not in this folder.
