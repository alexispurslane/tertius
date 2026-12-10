# Criteria 1, 3, 6 and 7 on the final head (#191)

- New = 6b9fb850b, the head of the branch. Main = 3e0aa5bc3.
- All runs are on aleph (RX 9060 XT, RADV), at 1920 × 1080 with a render scale of 2/3.
- Levels are display levels of 255 (Rec. 709 luma). Light is the luminance in scene units.
- The field = the light that the light volume holds. The map = the environment map, which is captured at the eye.
- The hand-over = the range from 5 to 8 m from the camera where the new read goes from the field to the map.
- Each still is the last capture of its script.

| Criterion | Result |
|---|---|
| 1, deck's floor row | Pass. No step is left. |
| 1, shadowed ground at tick 540 | **Fail.** The light falls to a third from 5 to 8 m. The fall is smooth, but its size is larger than main's rise. |
| 3, uniform far light | Pass. The largest error is 0.08%, and the bar is 2%. |
| 3, field on the deck's floor row | Stated. The field is 11% to 13% low. The old value is 24%. |
| 6, 18 against 22 cells | Pass. The walls change by 0.7 levels at most. |
| 7, the far store's output | Stated. At most 0.0014 ms. In the deck and the cabin, this is inside the spread of the runs. |
| 7, the removed exceptions | Stated. They save 0.10 to 0.16 ms, together with the fade that needed them. |

Worse than main:

- The shadowed ground at tick 540 changes by 3.07 times over the hand-over. On main it changes by 1.87 times.
- The orbit cabin's floor changes by +1.54 levels between 18 and 22 cells. On main it changes by -0.31. The criterion names only the walls.

## Criterion 1: the hand-over on two rows

The rows are `still-deck.json` at 0.47 of the width, and `still-handoff540.json` at 0.2 of the width (#189's row). The quantity is the indirect diffuse light as the composite adds it. The bins are those of `../floor-series.py`: 0.25 m of the distance from the outer grid's middle. This distance is the largest of the three axes' distances.

`../split-readout.py` (modes 11 and 13) spreads 16 stops over 8 bits, so one code is 13%. That is too coarse for the deck. `tools/fine-readout.py` spreads 4 stops, so one code is about 3%, and the mean over the pixels resolves less than a code. The tables and charts use the finer values. `rows.txt` has both.

### The deck's floor row

![Deck's floor row](row-deck.png)

The floor's paint makes the small waves, and they are the same on both trees. Divided by the floor's diffuse color ("without the paint"), the row shows the light alone:

![Deck's floor row without the paint](row-deck-without-paint.png)

| Deck's floor row | Main | New |
|---|---|---|
| Largest change over 0.5 m, 4 to 9 m | +5.6%, from 4.25 m | +5.4%, from 4.25 m |
| Largest change over 0.5 m, 5 to 8 m | +5.5%, from 6.5 m | +4.5%, from 5.75 m |
| The same without the paint | +4.5%, from 6.5 m | +1.5%, from 5.5 m |
| Light at 8 m over light at 5 m, without the paint | 1.110 | 1.047 |

No step is left on this row at 5 to 8 m.

| Distance, m | Main | New | Main, without the paint | New, without the paint |
|---:|---:|---:|---:|---:|
| 4.00 | 0.3484 | 0.3714 | 8.090 | 8.644 |
| 4.25 | 0.3358 | 0.3566 | 8.143 | 8.661 |
| 4.50 | 0.3444 | 0.3663 | 8.202 | 8.704 |
| 4.75 | 0.3546 | 0.3759 | 8.242 | 8.748 |
| 5.00 | 0.3561 | 0.3773 | 8.295 | 8.788 |
| 5.25 | 0.3580 | 0.3789 | 8.343 | 8.825 |
| 5.50 | 0.3519 | 0.3724 | 8.373 | 8.871 |
| 5.75 | 0.3509 | 0.3713 | 8.426 | 8.927 |
| 6.00 | 0.3636 | 0.3847 | 8.494 | 9.002 |
| 6.25 | 0.3664 | 0.3880 | 8.532 | 9.053 |
| 6.50 | 0.3622 | 0.3816 | 8.601 | 9.102 |
| 6.75 | 0.3769 | 0.3906 | 8.796 | 9.148 |
| 7.00 | 0.3822 | 0.3906 | 8.991 | 9.171 |
| 7.25 | 0.3800 | 0.3825 | 9.116 | 9.174 |
| 7.50 | 0.3872 | 0.3873 | 9.208 | 9.206 |
| 7.75 | 0.3934 | 0.3933 | 9.216 | 9.216 |
| 8.00 | 0.3936 | 0.3935 | 9.205 | 9.203 |
| 8.25 | 0.3931 | 0.3931 | 9.222 | 9.222 |
| 8.50 | 0.3822 | 0.3822 | 9.208 | 9.208 |
| 8.75 | 0.3855 | 0.3855 | 9.184 | 9.184 |
| 9.00 | 0.3934 | 0.3934 | 9.209 | 9.209 |

### The shadowed ground at tick 540

![Ground at tick 540](row-ground540.png)

| Ground row at tick 540 | Main | New |
|---|---|---|
| Largest change over 0.5 m, in percent | +37.9%, from 6.5 m | -26.4%, from 6.75 m |
| Largest change over 0.5 m, in scene units | +0.196, from 6.5 m | **-0.446, from 6.5 m** |
| Light at 8 m over light at 5 m | 1.87 | **0.326** (a fall of 3.07 times) |
| Display level at the settled exposure (-6.221 stops) | 9.0 at 6.25 m to 15.4 at 7.5 m | **28.6 at 5.25 m to 14.5 at 8 m** |

A step in the light's level is left at 5 to 8 m. The wide hand-over spreads it over 3 m. So the curve has no jump, and the change over 0.5 m is smaller than main's in percent. But the whole change is larger than main's, as a ratio, in scene units and in levels.

In the picture, the ground gets darker with the distance. I see no line there. Main is on the left, and each side has its own settled exposure:

![Ground at tick 540, main and new](ground540.jpg)

The two sources disagree. Without the hand-over, the field gives 6.8 to 7.0 along the whole row. The map at the eye gives 2.22. Both are irradiance over pi. The ground's diffuse color is 0.4.

To see which source is nearer the truth, I captured the map 0.12 m above the ground at five points of the row:

| Distance, m | Map captured at the point | Field on the row (new) | Field over map |
|---:|---:|---:|---:|
| 4 | 2.463 | 6.899 | 2.80 |
| 5 | 2.416 | 6.806 | 2.82 |
| 6 | 2.405 | 6.835 | 2.84 |
| 7 | 2.418 | 6.950 | 2.87 |
| 8 | 2.311 | 6.905 (at 7.75 m) | 2.99 |

The map at the eye is 4% to 10% below the map at the points. So the eye's place does not cause the disagreement. The field is 2.8 to 3.0 times the map at the same points. On main, the light at 5 m is 1.19 in the same unit, which is half of the map at that point.

This does not prove that the field is too bright by that factor. The capture lights its surfaces without indirect light, so the map lacks the bounce that the field holds (`../../issue-189/README.md`, section 3). Neither source is a full reference here. I did not trace the true light.

#197 captured a better reference at the same ground points: the far store at the point, which holds direct light and one bounce (`docs/research/issue-197/README.md` on the branch `issue-197-light-past-the-reach`). Over that reference (`tools/ref540.py`):

| Distance, m | Reference, irradiance over pi | Main | New |
|---:|---:|---:|---:|
| 5 | 9.80 | 0.12 | 0.70 |
| 7 | 8.69 | 0.20 | 0.38 |
| 8 | 8.75 | 0.25 | 0.25 |
| 9 | 8.86 | 0.25 | 0.25 |

The right light is nearly even along the row. Near the camera, new is much closer to it than main. Past 8 m, both read the same map at the eye, which is 4 times too dark. So the fall on new comes from the map past the reach. #197 replaces that read, and its second criterion names the hand-off film. The reference has one bounce and is not a full path trace.

| Distance, m | Main | New |
|---:|---:|---:|
| 4.00 | 0.4790 | 2.7657 |
| 4.25 | 0.4692 | 2.7565 |
| 4.50 | 0.4630 | 2.7455 |
| 4.75 | 0.4682 | 2.7386 |
| 5.00 | 0.4753 | 2.7248 |
| 5.25 | 0.4815 | 2.6629 |
| 5.50 | 0.4865 | 2.5423 |
| 5.75 | 0.4874 | 2.3869 |
| 6.00 | 0.4879 | 2.1946 |
| 6.25 | 0.4884 | 1.9769 |
| 6.50 | 0.5152 | 1.7617 |
| 6.75 | 0.6147 | 1.5398 |
| 7.00 | 0.7108 | 1.3159 |
| 7.25 | 0.8060 | 1.1338 |
| 7.50 | 0.8810 | 0.9954 |
| 7.75 | 0.8877 | 0.9077 |
| 8.00 | 0.8877 | 0.8878 |
| 8.25 | 0.8877 | 0.8877 |
| 8.50 | 0.8874 | 0.8874 |
| 8.75 | 0.8874 | 0.8874 |
| 9.00 | 0.8874 | 0.8874 |

## Criterion 3: the far light through the volume

### A uniform far light in open space

The test is `FarBorderTests.InOpenSpaceUnderAUniformSkyEveryLobeOfEveryCellIsTheMapsIrradianceAndTheFieldCarriesNoFarLight`. It passes on the new head. `uniform-report.patch` adds lines that print the measured values. `uniform.txt` holds them.

| Lobes, over all 14,024 cells | Light over the map's irradiance | Largest error |
|---|---|---|
| Diffuse | 1.00049 to 1.00077 | 0.08% |
| Glossy | 0.99999 to 1.00027 | 0.03% |

`AnOpenFloorTakesTheSkysLightOnceAtEveryDistance` reads the same light at the pixels of an open floor. On a matte floor 1.7 m below the eye, the error is at most 0.3% from 1 to 8.25 m. Three cases are outside 1%, and within the test's own limits: a glossy floor (-1.8% at 2 m and -2.5% at 7 m), and a matte floor 2.5 m below the eye (-2.5% at 3 m).

### The deck's floor row against the map captured at each point

![Field against the captured map](reference-deck.png)

The map is captured 0.12 m above the floor at each distance (`tools/reference-fine.py`). `reference-fade.patch` moves the hand-over to 7.99 to 8 m in the scratch tree, so that the row shows the field alone. All values are irradiance over pi.

| Distance, m | Map captured at the point | Field on the row | Error of the field | Error of the composited light, main | Error of the composited light, new |
|---:|---:|---:|---:|---:|---:|
| 3 | 9.648 | 8.551 (at 3.25 m) | -11.4% | | |
| 4 | 9.858 | 8.666 | -12.1% | -17.9% | -12.3% |
| 5 | 10.168 | 8.824 | -13.2% | -18.4% | -13.6% |
| 6 | 10.260 | 8.952 | -12.7% | -17.2% | -12.3% |
| 7 | 10.308 | 9.071 | -12.0% | -12.8% | -11.0% |
| 8 | 10.456 | 9.136 (at 7.75 m) | -12.6% | -12.0% | -12.0% |

- The field is 11.4% to 13.2% low. The criterion's old value is 24% low, but that readout had a code of 13%. So the two values do not compare exactly.
- The composited light is the row "without the paint" of criterion 1. It also holds the contact occlusion. Up to 7 m the new head is nearer the captured map than main. At 8 m they are equal.
- When the eye itself stands at the point, the field there is within -2.7% to +1.3% of the map. So most of the error comes with the distance from the eye. This fits the known limit that the border takes the eye's far light for every cell (#208).
- The field has no value at 9 m, because its read ends at 8 m.

## Criterion 6: an outer grid of 18 and of 22 cells

The setup is that of `../grid-size.md`. The exposure is held at the new head's settled stops with 18 cells: 4.2086945 for the hallway and 4.104968 for the orbit cabin. Main's changes come from `../grid-size.md`.

| Still | Region | 18 cells | 22 cells | Change, new | Change, main |
|---|---|---:|---:|---:|---:|
| Hallway | frame | 88.36 | 87.99 | -0.37 | -21.28 |
| | top left (wall) | 66.78 | 66.10 | -0.68 | -39.41 |
| | top right (wall) | 66.78 | 66.10 | -0.68 | -39.33 |
| | floor | 127.08 | 127.41 | +0.33 | -1.72 |
| Orbit cabin | frame | 93.31 | 93.83 | +0.52 | -0.26 |
| | top left (wall) | 70.57 | 70.57 | 0.00 | 0.00 |
| | top right (wall) | 72.22 | 72.22 | 0.00 | 0.00 |
| | floor | 121.21 | 122.75 | **+1.54** | -0.31 |

The earlier head gave +1.16 and +1.33 on the hallway's walls. The middle of the hallway's wall changes by -0.30, and on the earlier head by +3.5.

The hallway is above and the orbit cabin is below. From left to right: 18 cells, 22 cells, and the difference times 8.

![18 and 22 cells](grid91.jpg)

The wall passes because the hand-over now ends at 8 m at both sizes. The wall is 7.5 to 8 m away, so the map lights most of it at both sizes. On the earlier head, the hand-over moved from 7.5 to 9.5 m with the grid.

Over tiles of 1/32 of the width by 1/18 of the height, the largest changes are -3.14 levels at the foot of the hallway's side wall, and +3.03 levels in the orbit cabin.

### The patch

`../outer-22-head.patch` applies to 6b9fb850b. These numbers depend on the cell count:

| File | Number | 18 cells | 22 cells |
|---|---|---:|---:|
| `LightVolumePass.cs` | `OuterSide` | 18 | 22 |
| `LightVolumePass.cs`, `volume_layout.glsl` | `ListedBorderTaps` | 48,104 | 56,600 |
| `LightVolumeRestCache.cs`, `volume_layout.glsl` | `CellCount` | 14,024 | 18,840 |
| `LightVolumeRestCache.cs` | `SideOf` | 18 | 22 |
| `volume_layout.glsl` | `MaxSide` | 18 | 22 |
| `volume.glsl`, `volume_movers.glsl` | the offset of `LightBins` and of `MoverSteps`, in bytes | 16,155,712 | 21,703,744 |
| `volume_sweep.comp` | the workgroups that cover one slice | 2 × 2 | 3 × 3 |

The other buffers take their sizes from these numbers.

The checks before the pictures:

- The offsets of all 24 regions in the compiled shader are equal to those of the C# layout, at 18 and at 22 cells.
- The light volume's tests ran on the patched tree with the Vulkan validation layer on. The log has no validation message.
- The test of the border taps passes at 22 cells.
- Other tests hold 18-cell numbers, such as the side of the grid, the length of a room and the height of a roof. The patch adapts them, and they pass.
- One test fails at 22 cells: `AnOpenFloorTakesTheSkysLightOnceAtEveryDistance` for a glossy floor (roughness 0.35) at 7 m. It gives 0.935 of the map alone, and its limit is 3%. At 18 cells it gives 0.975 and passes. I did not trace the cause. The engine ships with 18 cells.

## Criterion 7: the cost of two parts

Each value is the median of 5 runs with `tools/ab-timing/ab_run.sh`. The range of the 5 runs is in brackets. `timings.txt` holds the neighboring passes and the frame. A first set of runs had outliers of up to 0.5 ms on the deck, so I repeated all six comparisons. The tables hold only the second set. The first set also showed the far output inside the spread in all three scenes, and a saving of 0.148 ms in the cabin. The whole head against main is not part of this measurement.

### The far store's extra output

The pass "environment faces", in ms:

| Scene | Without the far output | New | Difference |
|---|---|---|---|
| Deck | 0.1089 [0.1079, 0.1156] | 0.1103 [0.1067, 0.1124] | +0.0014, inside the spread |
| Cabin | 0.1522 [0.1518, 0.1548] | 0.1524 [0.1521, 0.1550] | +0.0002, inside the spread |
| Crowd | 0.0358 [0.0356, 0.0359] | 0.0362 [0.0360, 0.0363] | +0.0004, the ranges do not overlap |

So the runs show no cost in the deck and the cabin, and 0.0004 ms in the crowd.

`without-far-output.patch` writes the far store only in a frame that draws all six faces of the camera's map, such as the first frame. Every other frame lights its face with the shader that has no far output. The border pass still runs, and it reads the store of the last full refresh. So the other passes do the same work, and the only other change is that the border's far light gets old. The image and its memory stay.

### The removed exceptions

The pass "directional light volume", in ms:

| Scene | With the exceptions | Without them | Saving |
|---|---|---|---|
| Deck | 1.0322 [1.0300, 1.0366] | 0.9269 [0.9253, 0.9272] | 0.105 |
| Cabin | 1.5009 [1.4881, 1.5099] | 1.3395 [1.3343, 1.3499] | 0.161 |
| Crowd | 1.1834 [1.1813, 1.1848] | 1.0797 [1.0733, 1.0810] | 0.104 |

The ranges do not overlap in any scene.

- "With the exceptions" is 7aa569b98, the commit before the removal. "Without them" is 065a98bc0, the commit that removed them, with `exceptions-keep.patch`.
- That commit also removed `keep`, which the final head has again. The patch puts `keep` back, so `keep` is not part of the saving. Without the patch, the times differ by at most 0.0021 ms.
- The saving is for `roundedPass`, `auth`/`sAuth`, `rayLeavesOuterGrid` and the outer grid's fade together. The exceptions existed only because of the fade, so I did not time them apart from it.
- I measured the saving at that commit, not on the final head. Later commits added other work to this pass.

## Files

- `rows.txt`, `rows.json`: the two rows at both resolutions.
- `uniform.txt`, `timings.txt`: the measured values of criteria 3 and 7.
- `tools/`: the readouts, the analysis and the charts. `refpts.py` and `rows.py` use `docs/research/issue-189/tools/readout.py`.
