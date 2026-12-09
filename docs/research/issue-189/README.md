# Far light at the volume's border: the closed-room leak, the step at the box's edge and #91 (#189)

Research record of #189, the first sub-issue of epic #111. The prototype's code is not on main. It is in the patches
under [patches/](patches/), on top of main at fd5e8dc11. Every picture is in [pictures/](pictures/).

## Terms

| Term | Meaning |
|---|---|
| Light volume | Three nested grids around the camera, with cells of 0.25, 0.5 and 1 m and 16, 16 and 18 cells per axis. The outer grid's box is 18 m wide, so it reaches 9 m from the camera on each axis. 32 sweep directions. Each cell stores, per direction, light in rgb and a transmission in alpha. |
| Transmission | The share of a direction's light that comes from outside the outer grid's box without a plane in the way (the field's alpha). |
| Border input | What the sweep takes for a cell upstream of the outer grid's box: `parentOutgoing` for the outer level. On main it is no light and transmission 1. In the prototype it is the far store's light in that direction. |
| Far store | The eye-independent environment cube that the capture renders around the camera. |
| Option (a), the split store | The border input reads only the far store's texels whose surface lies outside the box. The irradiance that pixels read keeps every texel. Switch `TERTIUS_FAR_STORE=split`. |
| Share | `shareAt(level, grid, p, span) = clamp(side/2 − span − Chebyshev distance in cells, 0, 1)`. The cell share has span 0. The read share has span 1.5 cells, so on the outer grid a pixel reads the volume alone out to about 7.5 m. |
| Outer fade | The outer grid's last cell, where the cell share falls from 1 to 0, and the four exceptions that keep sky out of it: `roundedPass`, `auth`/`sAuth` (#75), the edge by rays and `keep`. |
| Variant D | The outer level's cell share is 1 everywhere, so the outer fade is gone. The finer levels keep their fade into their parent. Switch `TERTIUS_FAR_NO_FADE=1`. |
| Leak | Luma of a variant less luma of the same variant with the border input off (B), in levels of 255, at the scene's own settled exposure. |
| Luma | Rec. 709 luma of the final frame, in levels of 255. |
| Hand-over band | The ring between 6.5 and 7.5 m from the camera where the pixel read goes from the volume to the far store. |

The variants of the room test and of the stills:

| Name | Switches | What it is |
|---|---|---|
| main | none | main at fd5e8dc11 |
| B | clip, drop map, gray share 1, glossy off | far store clipped to the box, no border input |
| C | B + border | border input from the clipped store, with the outer fade |
| D | C + no fade | C without the outer fade |
| P | border + drop map + gray share 1 | border input from the full store |
| Pa | P + split | option (a) |
| Da | Pa + no fade | option (a) with variant D: the recommendation |
| Da-span0.5 | Da with `TERTIUS_FAR_READ_SPAN=0.5` | the outer read reaches 8.5 m |

## 1. The closed-room leak

Strips from left to right: main, B, C, D. Each room is closed. The sun and the sky are outside.

![16.6 m hall, main, B, C, D](pictures/room-16m-mainBCD.jpg)
![12 m hall turned 30 degrees, main, B, C, D](pictures/room-30deg-mainBCD.jpg)
![Open end, the control, main, B, C, D](pictures/room-open-mainBCD.jpg)

| Room | Region | main | B | Leak C − B | Leak D − B |
|---|---|---|---|---|---|
| As built, shifted half a fine cell, turned 45°, 12 m hall | all | | | 0 | 0 |
| 12 m hall turned 30° | floor | 161.6 | 201.9 | 47.5 | −3.4 |
| | ceiling | 176.0 | 198.7 | 51.0 | 0.4 |
| | far wall | 94.3 | 171.8 | 70.2 | −8.2 |
| 16.6 m hall, walls in the outer grid's last cell | floor | 181.3 | 243.1 | 11.9 | −43.6 |
| | ceiling | 192.5 | 207.2 | 47.8 | −2.9 |
| Open far end (control) | left wall, right wall, floor, ceiling | | | 7.5, 8.0, 11.0, 3.3 | 7.6, 8.1, 11.0, 3.35 |

The walls of the large halls read 255 in B, C and D, because the clipped store sees the sunlit outside. Their leak
reads 0 there for that reason only. Option (a) removes that cause (section 3).

Transmission of the closed rooms, per direction, read from the field:

| Room | Base (with the fade) | D |
|---|---|---|
| 12 m hall turned 30°, floor cells of the three levels | largest 0.022 to 0.026 | 0.0000 |
| 16.6 m hall, floor of level 0 | mean 0.050, largest 0.21 | 0.0000 |
| 16.6 m hall, cells by the left wall on level 2 | mean 0.18, largest 0.56 | 0.0000 |
| Open end (control) | 0.27 | 0.27 |

In the scenes, C − B with the glossy map dropped is 86.7 mean and 185.7 at the 99th percentile in the cabin, 40.9 and
98.1 in the cockpit and 0 in the crowd. These scenes are open. The open readout (`TERTIUS_FAR_READOUT=open`) shows
transmission above 0 nearly everywhere, through their openings. So this C − B is light through openings, not a leak.
The clip makes the orbit cabin read 255, so it cannot be measured with C.

Verdict: the planes hold the sky out of every closed room when the outer fade is gone (D). With the fade, the sky comes
in through walls that stand in the outer grid's last cell at a cell share of 1/2 or less. Section 2 names the line.

## 2. The fault, traced to its line

`volume_source.comp` writes the tap of an outer-grid cell whose line meets a plane:

```glsl
    float auth = level == Levels - 1 ? cellShare(level, fine, vec3(hit.cell) + 0.5) : 1.0;
    ...
    volume.taps[tapIndex] = packTap(1.0 - auth, visSides, code, frac, false);
```

`volume_prep.comp` rounds the pass of every tap:

```glsl
float roundedPass(float passShare)
{
    return passShare >= 0.5 ? 1.0 : 0.0;
}
...
        float tapPass = min(roundedPass(passShare), 1.0 - tapCov);
...
        float hPass = hasParent ? tapPassShare(selfTap) : (rayLeavesOuterGrid(c, step) ? 1.0 : 0.0);
...
        wParent = (1.0 - share) * effPass;
```

where

- `level` = the grid's level, 0 for the finest. `Levels − 1` is the outer grid.
- `hit.cell` = the cell whose plane blocks the tap's line.
- `cellShare(...)` = the cell share of that cell, 1 inside and falling to 0 across the outer grid's last cell.
- `auth` = how much of the wall the outer grid owns. 1 on the finer levels.
- `packTap(pass, ...)` = stores the tap. Its first argument is the share of the tap's light that passes the wall.
- `passShare` = that stored pass, read back in the prep.
- `tapCov` = the share of the tap that the wall's own light covers, 0 to 1.
- `tapPass` = the share of the upstream light that the sweep carries through the tap.
- `hPass` = 1 when the cell's straight ray leaves the box without a plane (`rayLeavesOuterGrid`), else 0.
- `share` = the cell's own cell share.
- `wParent` = the weight of the border input that the cell takes directly, before its taps.

A wall in an outer-grid cell with `auth` ≤ 1/2 stores a pass of 1 − `auth` ≥ 1/2. `roundedPass` makes that 1, so the
wall passes its taps whole. The edge by rays then adds `wParent` of sky on top. PR #193's review found the same fault
under a roof: shares of 0.51 and above give 0, and shares below 1/2 leak 0.24 at 0.49, 0.38 at 0.4, 0.61 at 0.25 and
0.92 at 0.05 (https://github.com/alexispurslane/tertius/issues/189#issuecomment-7560292824). The closed rooms
reproduce it at the side walls.

A small fix inside the fade: store a pass of 0 for a tap whose line a plane blocks, and keep `auth` only as the share
of the cover (`frac`). It is built in a research tree but not measured, because variant D makes the whole fade
unnecessary (section 4).

## 3. The source of a pixel outside the box (option (a))

The ground row at tick 540: the column at x = 0.2 of the frame, on the shadowed ground, against the Chebyshev distance
from the box's center. (a) reads the full store at the border. (b) cuts the store at the box.

![Ground row at tick 540](pictures/ground-row-540.png)

- At the box's edge (9 m) the step is about 0 for (a) and for (b). The cut at the box gains nothing over (a), so the
  cut stays at the box and (a) is the source of a pixel outside the box, as on main.
- In the hand-over band the field gives 33.4 and the map gives 15, a step of 2.2×. Main rises from 8.8 to 15 there.
- Da equals Pa in the band. With the read span 0.5, Da holds about 34 out to 7.5 m and falls to 14 at 8.45 m: the
  same step, 1 m farther out.

The step at 6.2 m, split by cause:

| Field variant | Luma | Part of the step |
|---|---|---|
| Drop map only, gray share 0.02 | 4.4 | near light |
| Drop map, gray share 1 | 6.0 | +1.6 from gray share 1 |
| Border, gray share 0.02 | 24.3 | +19.9 from the border's direct far light |
| Option (a), gray share 1 | 33.4 | +7.5 from border light that the gray share reflects; the capture has no such light, because it lights its surfaces without ambient light |

The border's direct light (about 20) is 1.33× the map's 15 alone. So two causes make the step: the capture lacks the
bounce of the far light (+7.5), and the border's direct light exceeds the map by a third.

Option (a) in the closed rooms (strips: main, Pa, Da, Da-span0.5):

![16.6 m hall, main, Pa, Da, Da-span0.5](pictures/room-16m-Pa-Da.jpg)
![12 m hall turned 30 degrees, main, Pa, Da, Da-span0.5](pictures/room-30deg-Pa-Da.jpg)

| Room | Region | main | Pa | Da | Da-span0.5 |
|---|---|---|---|---|---|
| 16.6 m hall | walls | 60.2 | 60.2 | 60.2 | 56.2 |
| | floor | 181.3 | 243.1 | 199.5 | 199.5 |
| | ceiling | 192.5 | 207.3 | 204.3 | 204.3 |
| 12 m hall turned 30° | left, right wall | 117.5, 133.4 | 134.6, 145.5 | 133.4, 140.8 | 125.3, 193.3 |
| | floor | 161.6 | 201.9 | 198.4 | 198.4 |

The walls of the 16.6 m hall read main's 60.2 under (a), where the clipped store gave 255. Under Pa the floor still
gets the sky through the fade (transmission 0.21). Da removes it: 243.1 falls to 199.5. The rest above main is the
gray share of 1 and the border's light, not sky. The read span of 0.5 makes the right wall of the turned hall 193
against 141, so it moves the step onto the walls of a large room.

## 4. Variant D and the four exceptions

#188's tests in variant D, from #193:

| Test | Base | D | D without `keep` | Base without `keep` |
|---|---|---|---|---|
| `TheCellsUnderARoofInTheOuterGridsLastLayerGetNoSkyThroughTheRoof`, eyes 0.1, 0.25, 0.4 | pass | pass | pass | pass |
| The same, eyes −0.1, −0.25, −0.4 (shares below 1/2) | fail: 0.38, 0.61, 0.84 | pass | pass | fail |
| `TheOuterGridsBottomLayerUnderARoofGetsNoSkyThroughTheRoof` | pass | pass | pass | fail: 0.0555 |
| #75's snap test (below) | pass | fail | fail | pass |
| The turned wall's wash | pass | pass | pass | pass |

| Exception | Needed in D | Why |
|---|---|---|
| `roundedPass` | no | The pass is 1 − `auth` = 0, so the rounding does nothing. The roof tests pass at every share. |
| `auth` / `sAuth` (#75) | no | Both are 1 on every outer cell. |
| The edge by rays | no | `wParent` = (1 − `share`) × ... = 0, so the ray test never runs. |
| `keep` | no | D without `keep` passes the roof tests, the bottom-layer test and the turned wall. |

The full suite under D ran 4,505 tests, and 12 fail:

- 4 pin the fade itself: `ACubeOfWallsInTheOuterGridsLastCellPassesTheSkyByOneLessTheirShare` (0 against 0.4 to 0.6),
  `ASunlitReflectorInTheOuterGridsLastCellSendsTheShareOfItsLight` (0.977 against 0.35 to 0.65), #75's snap test
  `TheSkyThroughWallsInTheOuterGridsLastCellChangesNoMoreAtASnapThanBetweenTheStepsBesideIt`, and the research test of
  the plain-sky border.
- 8 come from the research harness: 5 descriptor layout tests (binding 21), 2 allocation tests (the environment reads)
  and 1 upscaling test (`PreviousJitter`, where the research stores the box's corner).

The suite under D without `keep` was not run.

### #75's snap test, restated

#75's test asks that the sky through walls in the outer grid's last cell changes no more at a snap than between the
steps beside it. With a plain-sky border input, a wall that leaves the box at a snap leaves the sky behind it: D gives 0
then 4.45 at the snap, and the test fails. With the far store as the border input, the wall is in the store once it
leaves the box. So the restated need is: the light in a closed cube whose walls stand in the outer grid's last cell
stays at 0 at every step of a walk across a snap, and an open cube's light changes at a snap by no more than a small
part of its value.

`TheSkyThatAClosedCubeInTheOuterGridsLastCellLetsInAcrossASnap` (in the research tree) measures that. The cube has
black walls at ±8.4 m, 0.08 m thick, a white receiver at z −2.5 m and the sun outside. The settled walk takes 10 steps
of 2 cm, with a cut and 40 frames each. The moving walk takes 30 frames at 2 cm a frame. Each step reads the receiver's
HDR luma:

| Variant | Closed cube, settled | Closed cube, moving | Open cube, step at the snap |
|---|---|---|---|
| main | ≤ 1.5e-6 | ≤ 1.5e-6 | smooth (29.51 to 29.03, 30.42 to 30.1) |
| C | ≤ 1.5e-6 | ≤ 1.5e-6 | |
| D | ≤ 5.9e-7 | ≤ 5.3e-7 | 37.32 to 37.91 (+1.6 %) settled, 37.83 to 37.32 (−1.3 %) moving |

The closed values are about 10⁻⁷ of the open sky, so D keeps the closed cube dark across the snap. D's open cube steps
by 1.6 % at the snap. The walk below shows the snaps in a scene.

### The walk across the border

[walk-C-left-D-right.mp4](pictures/walk-C-left-D-right.mp4) is #126's cockpit walk (`scripts/walk-126.json`), 127
frames at one capture per tick, played at 60 fps: Pa (C with option (a)) on the left, Da (D with option (a)) on the
right. Both use main's settled exposure of 4.0428934 stops, so Pa and Da are about 1.2× brighter than main. Frame 68,
Pa on the left and Da on the right:

![Walk, frame 68, Pa and Da](pictures/walk-68.jpg)

The regions of the walk film: the side walls (x 0.02 to 0.2 and 0.8 to 0.98, y 0.3 to 0.7), the end walls beside the
bright opening about 10 m ahead (x 0.22 to 0.36 and 0.64 to 0.78, y 0.35 to 0.55) and the floor (x 0.3 to 0.7, y 0.75
to 0.98). The step of a frame is the change of its region's mean luma less the mean of the changes before and after it
(the rule of `LightVolumeRenderTests.StepAt`). The steps recur every 20 to 21 frames in all three films (frames 7, 28,
48, 68 and 89): those are the snaps. The table gives the largest step within one frame of each snap, and the largest
step anywhere else ([tools/popsnap.py](tools/popsnap.py)):

| Film | Region | Snap 7 | 28 | 48 | 68 | 89 | Elsewhere |
|---|---|---|---|---|---|---|---|
| main | end left | 2.61 | 4.15 | 6.03 | 4.05 | 0.96 | 3.08 |
| | end right | 3.66 | 0.41 | 5.12 | 1.47 | 0.34 | 1.94 |
| | side walls | 1.15 | 1.98 | 0.92 | 1.00 | 0.92 | 7.16 |
| | floor | 0.71 | 0.62 | 0.78 | 0.34 | 0.25 | 1.28 |
| Pa (C) | end left | 0.76 | 5.36 | 12.79 | 15.81 | 10.66 | 5.54 |
| | end right | 3.21 | 3.26 | 12.23 | 9.71 | 6.75 | 4.64 |
| | side walls | 3.66 | 4.33 | 4.31 | 7.70 | 6.89 | 7.39 |
| | floor | 2.75 | 2.47 | 2.11 | 0.78 | 0.75 | 7.19 |
| Da (D) | end left | 2.91 | 4.49 | 8.58 | 6.86 | 10.21 | 2.45 |
| | end right | 4.58 | 4.89 | 4.42 | 1.87 | 0.74 | 4.54 |
| | side walls | 5.09 | 3.74 | 2.81 | 1.13 | 6.35 | 7.40 |
| | floor | 3.95 | 3.10 | 1.30 | 6.03 | 3.43 | 8.89 |

The side walls' largest step elsewhere (about 7 in every film, frames 61 to 63) is the same in main, so it is not the
volume's. At the end walls D cuts C's largest snap step from 15.8 to 10.2 levels and the end right's from 12.2 to 4.9.
Main's largest is 6.0, so D still pops at the end walls, by up to 1.7× main's step. At the side walls C and D step
by up to 7.7 and 6.4 levels at a snap, where main steps by 2.0. No wall that just left the box
shows sky or a dark stale face in either film, so the margin clip (the far store cut one cell inside the box) was not
tried.

## 5. Stills at the free exposure

Main on the left, Da on the right, each at its own settled exposure (stops in the table).

![Cabin](pictures/free-Da-cabin.jpg)
![Cockpit](pictures/free-Da-cockpit.jpg)
![Crowd](pictures/free-Da-crowd.jpg)
![Orbit cabin](pictures/free-Da-orbitcabin.jpg)
![Ground at tick 540](pictures/free-Da-handoff540.jpg)
![Deck](pictures/free-Da-deck.jpg)

| Scene | main | Pa | Da |
|---|---|---|---|
| Cabin | 0.186 | −0.092 | −0.091 |
| Cockpit | 4.04 | 2.84 | 2.78 |
| Crowd | −9.213 | −9.222 | −9.222 |
| Orbit cabin | 4.21 | 4.13 | 4.13 |
| Ground at tick 540 | −6.22 | −6.22 | −6.22 |
| Deck | −3.14 | −3.28 | −3.29 |

- The cabin does not wash out at the free exposure.
- The cockpit's corridor gets brighter, and the exposure falls by 1.26 stops to hold it.
- The deck loses main's bright diagonal band at the hand-over.
- On the ground at tick 540 the shadow near the camera is lighter, and a darker band shows at about 7 m: the step of
  section 3.

## 6. #91 on main and with the prototype

Luma at a fixed exposure in #91's regions: the frame, the top left and top right of the walls (x 0 to 0.2 and 0.8 to
1, y 0.05 to 0.4) and the floor (x 0.3 to 0.7, y 0.7 to 1). The outer grid has 18 or 22 cells.

Orbit cabin at 4.2090797 stops (top: 18 cells, bottom: 22 cells, left main, right Da):

![Orbit cabin, 18 and 22 cells](pictures/orbit91-grid.jpg)

| Variant | 18 cells: frame, top left, floor | 22 cells: frame, top left, floor |
|---|---|---|
| main | 93.31, 74.57, 112.81 | 92.94, 74.57, 112.21 |
| P | 98.69, 74.57, 129.11 | 93.10, 74.57, 112.56 |
| Da | 96.81, 74.57, 123.35 | 92.92, 74.57, 112.18 |

Hallway at 4.2923393 stops (same layout):

![Hallway, 18 and 22 cells](pictures/hall91-grid.jpg)

| Variant | 18 cells: frame, top left, top right, floor | 22 cells: frame, top left, top right, floor |
|---|---|---|
| main | 86.49, 69.93, 69.92, 115.18 | 70.21, 43.16, 42.21, 113.28 |
| Da | 91.19, 69.93, 69.92, 129.56 | 64.16, 30.83, 30.46, 112.79 |

#91 asks that the image change by at most 1 level when the outer grid grows from 18 to 22 cells. Main meets it in the
orbit cabin (0.6 at most) and fails it in the hallway (the walls fall by 27 levels). Da fails it in both: the orbit
cabin's floor falls by 11, and the hallway's walls fall by 39. The prototype does not settle #91. The orbit cabin's
floor is probably the hand-over band's step of section 3: at 22 cells the band moves past the floor, and the floor
returns to main's value. Why the hallway's walls darken at 22 cells, on main and more with Da, is not traced.

## 7. Cost

`tools/ab-timing` on aleph's RX 9060 XT: main at fd5e8dc11 in its own checkout against the prototype with Da's
switches, one warm-up and 5 interleaved rounds, headless at 1920 × 1080 (render scale 2/3). GPU frame span without the
capture pass, median of the 5 runs, in ms:

| Script | main | Da | Change | Light volume pass |
|---|---|---|---|---|
| Deck (`temporal-upscale-timing`) | 6.950 | 7.289 | +0.339 (+4.9 %) | 0.991 → 1.359 (+0.368) |
| Cabin (`ter-kh4g-cabin-timing`) | 8.048 | 8.326 | +0.278 (+3.5 %) | 1.451 → 1.753 (+0.302) |
| Crowd (`ter-kh4g-crowd-timing`) | 7.094 | 7.468 | +0.374 (+5.3 %) | 1.144 → 1.508 (+0.364) |

Every run of the prototype is slower than every run of main. The whole change is in the light volume pass, +0.30 to
+0.37 ms (+21 to +37 %). The research did not split that cost between the border input's reads of the far store and
the rest of the prototype. The research code is not tuned. #191 must measure its own build against the 8.6 ms budget.

## 8. Recommendation for #191

1. Take the far store as the border input, with option (a): the border reads the store's texels outside the box, and
   a pixel outside the read's reach reads the full store's irradiance, as on main. Keep the store's cut at the box.
2. Remove the outer fade and its four exceptions together (`roundedPass`, `auth`/`sAuth`, the edge by rays, `keep`).
   Variant D keeps every closed room at transmission 0, passes #188's roof tests at every share, and needs none of the
   exceptions. Replace the two tests that pin the fade and #75's snap test with the closed-cube snap test of section 4.
3. Close the hand-over seam. The field's light in the band is 2.2× the map's. +7.5 levels of it is the bounce of the
   far light, which the capture lacks because it lights its surfaces without ambient light. The border's direct light
   is 1.33× the map. A read span of 0.5 cells moves the seam 1 m out but does not close it.
4. Expect two costs. The walls step at the snaps by up to 10 levels in D, against 6 on main (section 4). The light
   volume pass costs 0.30 to 0.37 ms more in the untuned prototype (section 7).

## Open points

- The glossy light can count twice: the glossy map's alpha times the map, and the field's glossy light with the
  border. The research turned the glossy map off (`TERTIUS_FAR_GLOSSY=1`) in B and C. Pa and Da keep it.
- The border input reads the eye-independent cube in a fragment stage, behind a barrier that the research added.
- The research's environment reads allocate, so 2 allocation tests fail. Production must not allocate there.
- The full suite of D without `keep` did not run.
- D's open cube steps by 1.6 % at a snap, and the walk's walls step by up to 10 levels at a snap. The cause (the far
  store's own snap, or the border cells that change at a snap) is not traced.
- The cost of the light volume pass is not split by cause.
- #91 fails with the prototype (section 6).

## Files

- [patches/](patches/): the research commits on top of fd5e8dc11. [patches/outer-22/](patches/outer-22/) makes the
  outer grid 22 cells for #91.
- [tools/](tools/): the take, film, queue, leak, readout, row, chart, region and timing scripts.
- [scripts/](scripts/): the still and walk scripts.
