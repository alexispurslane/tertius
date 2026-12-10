# A blend of the outer grid's lobes across its snaps (#191, criterion 5)

Branch `issue-191-snap-blend`, from 88e5ef48d. On the walk, the snaps step less than main's on every wall. The blend
costs a lag of up to 8 frames in the outer grid's light after each snap.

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

A new anchor (THE ANCHOR), a jump of more than one cell in one frame, and a frame that stopped before the bounces start
without history. Only the read's lobes blend. The field, the finer grids' borders and the second bounce keep the frame's
own light, so the blend does not feed back into the light.

## The walk

#189's walk (`walk-126.json`), main's held exposure of 4.0428934 stops, 127 frames, steps in levels of 255 (the rule of
`snap-steps/tools/steps.py`):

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
| the snap blend | end left | 0.60 | 1.16 | 0.90 | 0.17 | 0.25 | 2.10 |
| | end right | 0.48 | 0.46 | 0.45 | 0.12 | 0.35 | 4.54 |
| | side left | 0.55 | 0.50 | 0.32 | 0.88 | 0.85 | 5.35 |
| | side right | 0.11 | 0.40 | 0.29 | 0.63 | 0.33 | 6.06 |
| | floor | 1.46 | 0.81 | 0.25 | 0.68 | 0.81 | 11.05 |

Every wall meets criterion 5 at every snap. The floor meets main's largest step (1.07) at four snaps. At snap 7 it steps
by 1.46 against main's 0.81 there. The steps elsewhere are 88e5ef48d's own, because the blend only acts after a snap.

The blend spreads each change over 8 frames instead of removing it: at snap 68 the floor rises by about 7 levels over the
8 frames, where 88e5ef48d rises by 7.35 in one frame.

## The lag

- After each outer snap, the outer grid's light at a place is up to 8 frames (133 ms at 60 fps) behind. Outside those
  8 frames there is no lag at all.
- On the walk, the outer grid snaps about every 20 frames, so about 40% of the frames blend.
- A camera that crosses one outer cell (1 m) in fewer than 8 frames, above 7.5 m/s at 60 fps along one axis, starts a new
  blend before the last one ends. Its shown lobes then trail the new ones for as long as it moves at that speed.

## Criteria 1 and 3

A settled still shows the frame's own lobes, because no snap happened in its last 8 frames. So criteria 1 and 3 are
88e5ef48d's. The held deck and cabin stills are bit-identical to 88e5ef48d's, so criterion 1 reads ×1.015 on the deck's
indirect diffuse and ×1.704 on its held band, and criterion 3 reads 0.890 at 3 m and 0.800 at 5 m on the deck.

## Tests

- `LightVolumeSnapBlendTests` (3, new): at the snap's frame each cell shows 1/8 of its new lobes and 7/8 of the last
  frame's lobes at its place, the entering cells show their new lobes, and the blend ends after 8 frames. The first one
  fails on 88e5ef48d (error 6.83 against a brightest lobe of 7.96).
- `GpuTimingTests` lists the new step "snap blend".
- LightVolumeFurnaceTests (4), FarBorderTests (18), LightVolumeOuterEdgeTests (8), LightVolumeOpenAirTests (11) and
  LightVolumeRenderTests (44, 1 skipped) pass. The pre-commit hook ran the whole Rendering suite in Checked.

## Cost

`tools/ab-timing/ab_run.sh`, 5 interleaved runs of each tree, exports of 88e5ef48d and 40082b3b6, medians in ms:

| Script | Light volume pass, 88e5ef48d | Light volume pass, blend | GPU frame, 88e5ef48d | GPU frame, blend |
|---|---|---|---|---|
| temporal-upscale-timing (deck) | 0.963 | 0.968 (+0.006) | 6.936 | 6.918 (-0.018, within the noise) |
| ter-kh4g-cabin-timing | 1.382 | 1.385 (+0.002) | 8.015 | 8.005 (-0.010, within the noise) |
| ter-kh4g-crowd-timing | 1.104 | 1.112 (+0.008) | 7.065 | 7.072 (+0.007, within the noise) |

The store runs in every frame. The blend itself runs only in the 8 frames after an outer snap.

## Files

- [pictures/walk-main-left-snapblend-right.mp4](pictures/walk-main-left-snapblend-right.mp4): the walk at game speed
  (one tick per frame, 60 fps), main left, the snap blend right.
- [pictures/snap28-frames28-29-main-top-snapblend-bottom.jpg](pictures/snap28-frames28-29-main-top-snapblend-bottom.jpg):
  frames 28 and 29, main on top, the snap blend below.
