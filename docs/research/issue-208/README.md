# Where the light volume loses its light (#208)

Status, 2026-12-10: paused at 9bde4027f before the gate. Main (with #92 and #112) is merged, C stays, and the far store no longer holds THE SURROUNDINGS. The CPU far-light tests pass. No GPU evidence for the gate was taken.

The light volume carries light correctly inside its box. It lost light at the box's border, because the border gave every cell the far light that the eye sees. Now the far light enters at the box's faces, each place on a face reads it for itself, and the sweeps carry it inward.

The first half of this report is the diagnosis, measured on c2fd558e8. The second half starts at "The first build" and covers the fix.

## Terms

| Term | Meaning |
|---|---|
| Box | The outer grid of the light volume: 18 cells of 1 m on each axis around the camera. |
| Far light | Light whose last surface before the receiver lies outside the box. |
| Far store | A cube map at the eye, 128 texels a side, with the light of the surfaces outside the box. At the diagnosis it was black where the eye's first surface lies inside the box (THE FAR MASK). Design C keeps the surfaces outside the far box and thin strips inside it (THE FAR BOX in `volume_layout.glsl`). |
| Border light of a direction | The far store's light, summed over the cone of one of the volume's 32 directions (`volume_border.comp`). |
| T_d | The share of a cell's line along direction d that reaches the box's border, from 0 to 1. |
| Up lobe | A cell's light on a surface that faces up, as E / π in luma. |
| Number of surfaces | How many surfaces a path meets between the light source and the receiver. The volume carries one and two. |

All engine values come from one frame per scene on c2fd558e8, at frame 23 of a still script. All traced values come from `tools/pt.cpp`, which reads the same frame's triangles, paints and lamps. The rows are the four cells of the 1 m grid above the floor in front of the camera, about 0.4 m over the floor, from 2.4 to 5.9 m.

## The reference of the orbit cabin was wrong twice

1. #197 gave 0.0085 for the floor at 6 m, from light of at most two surfaces. The sun stands straight above that cabin. In the tracer it grazed the outer window sills and lit a strip a few millimeters wide, which the engine's shadow map cannot resolve.
2. The first version of this report left the sun out (`NOSUN=1`) and gave 0.0054. That also left out the sunlit Earth below the cabin, whose light really enters through the windows.

The values here come from `SUNFAR=1`: the sun lights only what lies more than 1 km away. With Earth, the mean of the first four cells is 0.26 from at most two surfaces and 0.67 in all. The lamps alone give 0.0055 and 0.0126. So Earth gives 98% of the cabin's light. The first version's "0.31 of the traced light" and "81% of the loss from three and more surfaces" were wrong.

The error also hid the flood of the first build. The prediction for the cabin's ceiling, "by place from a store without near surfaces", gave 0.0016 to 0.0024 without Earth, where 0.0017 to 0.0031 is right. With Earth it gives 5.0 to 9.6, where 0.43 to 0.46 is right.

## The causes

Mean up lobe of the four cells. "Share" is the part of the scene's lost light.

| Part of the light | Orbit cabin: engine / traced | Share | Walk, frame 30: engine / traced | Share | Exit cabin: engine / traced | Share |
|---|---|---|---|---|---|---|
| Starts and stays inside the box | 0.0024 / 0.0027 | 0% | 0.0208 / 0.0265 | 1% | 0.0087 / 0.0079 | 0% |
| From outside, then one surface inside | 0.0001 / 0.185 | 28% | 0.0018 / 0.0332 | 8% | 0.0135 / 0.0092 | -1% |
| Straight from outside | 0.0013 / 0.071 | 11% | 0.0047 / 0.3589 | 87% | 0.2617 / 0.9049 | 99% |
| Three and more surfaces | 0 / 0.412 | 62% | 0 / 0.0147 | 4% | 0 / 0.0124 | 2% |
| All | 0.0038 / 0.671 | | 0.027 / 0.433 | | 0.284 / 0.934 | |
| Engine ÷ traced | 0.006 (0.015 of two surfaces) | | 0.06 | | 0.30 | |

The exit cabin's mean hides an error of both signs. At 2.4 m the cells get 0.20 of the light straight from outside, and at 7.4 m they get 6.8 times it.

The part that starts and stays inside was measured with the border light set to 0. Single cells lie between 0.80 and 1.23 of the traced value, but for one cell of the walk at 0.53.

## Stage by stage

| Stage | Engine ÷ traced | Verdict |
|---|---|---|
| Direct light on the planes, orbit cabin | 1.00 | Right |
| Direct light on the planes, walk and exit cabin | 1.21 and 1.38 | Adds light. The exit cabin's amount is tiny (0.003 against 0.002) |
| Taps and sweeps (`tapPass`, `keep`), light that stays inside the box | 0.91 orbit cabin, 0.79 walk, 1.10 exit cabin | Not the cause |
| Far store, mean of each lit face | 0.97, 1.10 and 1.46 in the walk, 1.01 to 1.38 in the exit cabin | Loses no light that it is meant to hold |
| Border light with T_d, straight from outside | 0.75, 0.01 and 0.29 | The cause |
| The pixel's read ÷ the lobes, 3 to 5 m | 0.99 to 1.03 orbit cabin, 0.79 to 1.27 walk, 0.76 to 1.16 exit cabin | Not the cause |

The engine's store also holds the light of the eye's surroundings, and the tracer's store values do not. So the store's ratio can lie above 1.

## Why the border loses the light

The far light of one surface, with each step that loses some of it. Each row reads the true surfaces with the engine's own T_d. Means of the same cells.

| Read | Walk | Exit cabin |
|---|---|---|
| Traced | 0.350 | 0.888 |
| From the cell's place, every surface, with the engine's T_d | 0.135 | 0.913 |
| From the cell's place, from a store that leaves out the surfaces inside the box | 0.102 | 0.898 |
| From the cell's place, from today's far store | 0.019 | 0.171 |
| Today: the eye's border light for every cell | 0.005 | 0.262 |

Three things go wrong:

1. **The mask counts occlusion twice.** The store is black where something near hides a far surface from the eye. T_d then takes away what is hidden from the cell. A surface must pass both tests, but only the second one is right. Of the far light that reaches the walk's cells, the eye sees 10 to 17% of its surfaces. A store without the surfaces inside the box sees 64 to 78%.
2. **The light is read at the eye's place.** The exit cabin's cells at 6 to 7 m get the light that the eye sees through the glass. From their own place, a dark wall just outside the box stands there.
3. **One line per direction** ([#205](https://github.com/alexispurslane/tertius/issues/205)). In the walk, the light enters through narrow windows. At 2.9 m every line that could carry it is closed, and T_d is 0.

The order matters. The third fault costs the most in the walk, but repairing it alone brings almost nothing, because today's border light for those directions is nearly 0.

## More bounces

A third pass of the sweeps raised the orbit cabin's cells from 0.00384 to 0.00426, the walk's from 0.0273 to 0.0305 and the exit cabin's from 0.284 to 0.289 (`tools/passes.patch`). That was with the old border, so Earth's light was missing from the orbit cabin.

## Limits of this diagnosis

- It covers one row of cells and one frame per scene. The deck was not traced.

## The first build

The first build read the far light for each cell of the border along the cell's own lines, from a far store that left out every surface inside the box (`research/issue-208-read-per-cell`, 1b6ce53e0). It flooded closed rooms:

| Scene | Settled stops, base | Settled stops, first build |
|---|---|---|
| Orbit cabin | 4.11 | -1.32 |
| Closed hall, 30 m | 4.63 | -1.60 |
| Closed hall, 30 m, turned | 4.16 | -1.60 |
| Closed hall, 40 m | 4.59 | -1.60 |
| Closed hall, 16 m | 4.35 | 4.35 |
| Open hall | -7.51 | -7.51 |

A lower number of stops means a brighter picture. In the 30 m hall, the far light that reached the floor from below, at heights of -0.65, 1.35, 3.35 and 5.22 m, was 1.03, 5.43, 4.10 and 1.44. Of it, 100, 96, 81 and 48% came along lines that the hall's floor must stop inside the box. A line started at a cell inside the box, so it ran through the floor, and the store had no floor to stop it.

| Orbit cabin, first build | Closed hall of 30 m, first build |
|---|---|
| ![The orbit cabin flooded by the first build](pictures/first-build-orbit-cabin.png) | ![The closed hall flooded by the first build](pictures/first-build-hall-30.png) |

## Design C

Design C lets the far light enter at the box's faces. No line of the read runs inside the box. The sweeps carry the light inward, with the same blocking as all other light of the volume (w = 1).

```mermaid
flowchart LR
    S["far store: a cube at the eye, 128 texels a side<br/>surfaces outside the far box, and thin strips inside it"] --> P["border's places: 1,944 places on the box's faces<br/>each reads 16 cones along 64 arcs, on its turn"]
    P --> F["far field: the far light at each cell and direction<br/>carried inward by the first bounce's sweeps"]
    F --> L["the cells' lobes, and the pixels that read them"]
```

### The far box and the strip

The far store keeps a fragment when it lies outside the far box. The far box is the volume's box made smaller by `FarBoxInset`, 1 m on each side. It also keeps a fragment inside the far box when that fragment is a thin strip seen from the eye: its strip angle h (1/r − 1/f) is at most √2 π / W rad. In it:

- h is the distance from the fragment's plane to the eye.
- r is the fragment's distance from the eye.
- f is the distance from the eye to the box's face along the same direction.
- W is the store's face size in texels.

At W = 128 the limit is 2.0°. The rule is `farStoreKeeps` in `environment_face.frag`. The strip limit must follow the step of the read. A fixed limit of 0.035 rad leaked in the tests, whose store has 32 texels a side and a step of 5.6°.

A kept surface shows its own light. Without the strip rule, the near part of a floor below the eye lay inside the far box, and the store left it out. So the read passed under the floor and took the sunlit ground beyond it. That is the flood of the first build.

### The read at the border's places

Each place on a face of the box reads the far store along thin lines, which follow half circles (arcs) from the place's direction (far_light.glsl, THE LINE and THE ARC). One march along an arc settles all the lines of that arc. A place has 64 arcs, with a step of two texels (π / W, 1.41° at W = 128). A line ends at the first surface that it goes behind, and takes that surface's light. An arc ends before its first line that runs into the box. The places read on turns, a sixth of them each draw, and the read eases in over one turn, as the faces of the map do (`face_ease.glsl`).

### The margin and the step

The margin (the inset of the far box) and the step were chosen together. The worst case is a shallow line that crosses just past a face. Mean far light over traced, cells near the eye / cells at 4 to 8 m, computed on the CPU from the dumps:

| Scene | Inset 5 m | Inset 2 m | Inset 1 m with the strip (built) |
|---|---|---|---|
| Deck | 0.76 / 0.72 | 0.81 / 0.87 | 0.82 / 0.88 |
| Hand-off | 1.01 / 0.92 | 1.03 / 0.95 | 1.03 / 0.95 |
| Exit cabin | 0.84 / 0.86 | 0.91 / 0.94 | 0.89 / 0.91 |
| Walk, frame 30 | 0.37 / 0.33 | 0.79 / 0.80 | 0.84 / 0.85 |
| Orbit cabin, mean inside the cabin | 0.00129 | 0.00127 | 0.00127 |

An inset of 2 m without the strip rule leaked on the GPU. The floor of a closed hall read 0.06, 2.35 and 3.50, and halls with a low eye read up to 8.13. An inset of 6 m with a step of three texels failed the test "overhead" (1.07 against 1.06).

The error of the far lobes on the CPU, before (T_d · F, the eye's light for every cell) and with C:

| Scene | Near the eye | At 4 to 8 m |
|---|---|---|
| Deck | 0.204 → 0.190 | 0.388 → 0.209 |
| Hand-off | 0.331 → 0.219 | 0.718 → 0.411 |
| Exit cabin | 0.086 → 0.089 | 0.165 → 0.092 |
| Walk, frame 30 | 0.522 → 0.374 | 0.657 → 0.444 |

## Closed halls

`ClosedHallResearch197` (not committed, a copy is in `build/`) gives the settled stops of each hall and the mean of its darkest pixels, in levels of 255:

| Hall | Base | C |
|---|---|---|
| 30 m | 4.634 stops, dark mean 0.007 | 4.577, 0.007 |
| 16 m | 4.351 | 4.351 |
| 40 m | 4.591, dark mean 0.002 | 4.532, 0.002 |
| Open | -7.507 | -7.507 |
| 30 m, turned | 4.156, dark mean 16.7 | 4.081, 19.9 |

The turned hall leaks on the CPU even when the border's light is exact. So that light comes through the taps and the planes, and belongs with #200. The tests that every closed hall reads 0 at the border pass (`FarLightAtAPlaceTests`, 12 halls).

## Tests and shader mutants

The whole rendering suite passes on the merged head: 4,724 tests, 0 failed, 18 skipped. Two tests came with the merge of main:

- `AfterACameraCutNoPlaceOnTheBorderShowsTheLightOfTheOldPlace`: after a camera cut, the border's places show what a new renderer shows at the new place. Without main's cut rule, the far field keeps 6.5% of the old place's light from a white wall beyond the box. From a white floor inside the box, which the store keeps as a strip, it keeps 0.5%.
- `APanelThatTheGridsMoveLeavesOutsideTheBoxLightsTheBorderOnTheDrawOfTheMove`: the inset of the far box holds a surface that a grid move uncovers.

Coverage tools do not reach the shaders, so a hand-made mutation run stands in for them (`build/mutants.py`, `build/mutants-run.sh`). Each mutant changes one line of the build. The far tests (88) ran on each mutant.

| Mutant | Change | Result |
|---|---|---|
| keep-no-strip, keep-all | The far store keeps no strip, or every fragment | Killed, 13 and 12 tests fail |
| inset-0 | No inset of the far box | Survived at first. Killed by the new test of the grid move |
| inset-2 | An inset of 2 m | Killed, 2 |
| strip-x2, strip-half | The strip limit doubled or halved | Killed, 6 and 12 |
| store-size-32 | The strip limit of a store of 32 texels at any size | Killed, 3 |
| line-never-ends | A line never ends at a surface | Killed, 13 |
| line-ends-strict | `>=` becomes `>` where a line ends | Survived. Equivalent: the two differ only where two products are exactly equal, and then the line ends one texel later on the same surface |
| arc-floor | Each arc loses its last line, the one within a step outside the face | Survived. Judgment call: a band of glow that only lines grazing the face see changed the top layer's far light by at most 3.5% (12.24 against 11.81). A test at that margin would be fragile |
| arc-into-box | The arcs run into the box | Killed, 28 |
| behind-ignored | A place behind a surface reads its lines | Killed, 4 |
| no-shift, sine-weight-off, arc-weight-off | The arcs' shifts or the lines' weights are wrong | Killed, 4, 10 and 10 |
| new-on-axis-ignored | A place that a move makes new along its own axis waits for its turn | Killed, 1 |
| turn-same | Every place reads on the same draw of a turn | Survived. Judgment call: the hash only spreads the read's GPU work over the draws, and changes no light |
| no-ease | A place shows its new read at once | Killed, 1 |
| places-not-held | The places wait for their turn after a reset | Killed, 1 |
| ring-not-moved | The places' ring does not follow the grid | Killed, 2 |
| stars-off | The sky's stars are left out of the far light | Killed, 2 |
| sweep-border-off, sweep-parent-off, sweep-tap-off | A sweep drops the far light from the border, from the coarser grid or from the slice before | Killed, 40, 17 and 28 |

21 of 24 mutants are killed. Of the 3 that survive, one is equivalent and two are judgment calls.

## Pictures

Each picture has four parts. Top left: the base, main before design C (6eb6a8533). Top right: design C at the base's settled exposure. Bottom left: design C at its own settled exposure. Bottom right: the base's frame with its indirect diffuse light replaced by the path-traced light of all bounces (`tools/pt.cpp`, 512 paths per pixel at every second pixel), at the base's exposure. The orbit cabin's traced part is at -1.6 stops, because it would be white at the base's exposure. The grain is the tracer's noise. The stills come from the build before the merge of main at 09540dd00 (604b3f54a). The merge changes them by a mean of at most 0.12 levels of 255, in the base and in C alike.

| Scene | Settled stops: base, C | What to look at |
|---|---|---|
| ![The walk at frame 30](pictures/c-walk-frame-30.jpg) | 2.680, 2.536 | The two lamp housings at the upper left turn bright, and the tracer agrees (levels base 148 and 41, C 254 and 249, traced 254 and 232). The underside of one housing is too bright (C 201, traced 137, base 67). The near floor is brighter, and nearer to the traced floor |
| ![The exit cabin](pictures/c-exit-cabin.jpg) | -0.016, -0.166 | Nearly the same. The floor at 5 to 7 m is a little darker. The window light on the near floor is still missing (see "Why C loses the exit cabin's window light") |
| ![The orbit cabin](pictures/c-orbit-cabin.jpg) | 4.106, 4.030 | The near floor is brighter, with a soft edge at the hand-over. Earth's light is still missing |
| ![The deck](pictures/c-deck.jpg) | -3.166, -3.138 | The near left floor is a little darker, with a plainer edge |
| ![The hand-off at tick 540](pictures/c-handoff-540.jpg) | -6.221, -6.221 | The door frame of the ship is now lit |

## Films

Base left, C right, at game speed, each side at its own exposure.

- `pictures/c-film-exit.mp4`, the walk to the exit. The mean second difference of the frames (a measure of flicker) is 0.101 in both. The largest is 3.45 in the base and 3.55 with C.
- `pictures/c-film-handoff.mp4`, the hand-off. The mean is 1.847 in the base and 1.895 with C. Frames 1 to 10 change more with C (frame 8: 1.65 against 2.61), because the lit door frame slides past the camera. No light pops in or out at the 1 m snaps.

## The volume against the tracer

Mean up lobe of the first four cells over the traced value, all light:

| Scene | Before | With C | Before, over light of at most two surfaces | With C, same |
|---|---|---|---|---|
| Orbit cabin | 0.006 | 0.011 | 0.015 | 0.028 |
| Walk, frame 30 | 0.063 | 0.204 | 0.066 | 0.211 |
| Exit cabin | 0.302 | 0.278 | 0.306 | 0.282 |

By cell:

| Walk, frame 30 | 2.9 m | 4.0 m | 4.9 m | 5.9 m | 6.9 m |
|---|---|---|---|---|---|
| Before | 0.103 | 0.040 | 0.071 | 0.057 | 0.043 |
| With C | 0.193 | 0.137 | 0.231 | 0.252 | 0.256 |

| Exit cabin | 2.4 m | 3.4 m | 4.4 m | 5.4 m | 6.4 m | 7.4 m |
|---|---|---|---|---|---|---|
| Before | 0.207 | 0.231 | 0.483 | 0.877 | 3.81 | 6.02 |
| With C | 0.205 | 0.221 | 0.425 | 0.712 | 1.75 | 1.36 |

The exit cabin's false light at 6 to 7 m falls to a third and a fourth. Its mean falls a little, because the false light went away and the true light at 2 to 3 m did not come.

## The floor at the hand-over

The hand-over is where the pixels stop reading the light volume and read the environment map. It fades over 5 to 8 m from the eye. The step is the floor's mean brightness at 7.5 to 8 m minus its mean at 6 to 6.5 m. The edge is the largest change over 0.5 m inside 5 to 8.5 m, minus the change that the traced floor has there. The wide step, 8 to 8.5 m minus 4.5 to 5 m, lies outside both ends of the fade. All values are display levels of 255 at the base's exposure, in the middle of the picture (0.4 to 0.6 of its width). `results/band.txt` has all widths.

| Scene | Step: base / C / traced | Edge: base / C / traced | Wide step: base / C / traced |
|---|---|---|---|
| Walk, frame 30 | +58.6 / +47.4 / +23.2 | -9.4 / +8.7 / +24.1 | +122.3 / +110.4 / +91.3 |
| Exit cabin | +47.9 / +57.0 / +21.7 | +23.9 / +25.6 / -8.2 | +136.0 / +149.6 / +42.9 |
| Orbit cabin | +4.0 / -3.1 / +0.2 | +1.5 / +2.2 / +0.2 | +8.9 / -2.1 / 0.0 |
| Deck | +10.9 / +11.0 / +8.0 | -2.1 / -2.2 / -2.7 | +20.3 / +22.3 / +16.7 |

At the sides of the picture, the orbit cabin's step grows with C (width 0.2 to 0.4: -3.0 → -12.2, width 0 to 0.2: -14.9 → -26.1), and so does the deck's at the left (+19.0 → +24.9, traced +16.1). The orbit cabin's traced floor is white (about 251) at the base's exposure, so its traced step says little there. The far side of the hand-over reads the map at the eye. That side is #197's.

## Cost

GPU time on aleph (RX 9060 XT, Linux, 2/3 render scale), against main at 09540dd00, with medians of each tree's runs. The cost bar is the exit cabin, which is at about 8.40 ms of 8.6.

| Scene | Runs | Frame | Light volume pass | Environment faces |
|---|---|---|---|---|
| Exit cabin (`ter-kh4g-cabin-timing`) | 8 and 8 | 8.272 → 8.408, +0.136 ms, every run differs | 1.643 → 1.745, +0.102 | 0.154 → 0.152 |
| Deck (`temporal-upscale-timing`) | 4 and 4 | 6.978 → 7.261, +0.283 ms | 0.988 → 1.158, +0.170 | 0.109 → 0.164, +0.055 |

In the deck's run of 8, most frames fell into the GPU's slow memory mode in both trees, so its frame times are noise there. Its passes agree with the run of 4: +0.119 ms in the light volume and +0.050 ms in the environment faces. The environment faces cost more on the deck because the far store now draws the surfaces behind the near ones.

The read at the border's places runs beside the tap visibility, so the GPU is busy with other work during most of its time. So its cost is small and depends on the scene.

### Cheaper forms

Each form was timed in one interleaved run with main and the built form (4 runs each), and the far tests ran on each. In that run main's light volume pass took 1.671 ms in the exit cabin and 0.988 ms on the deck.

| Form | Exit cabin, light volume pass | Deck, light volume pass | Far tests |
|---|---|---|---|
| Built: 64 arcs, a step of two texels, a turn of 6 draws | 1.747 | 1.158 | Pass |
| 32 arcs | 1.733 (-0.014) | 1.107 (-0.051) | 3 fail: a place's light after a grid move is off by 0.128 and 0.148 of the brightest (limit 0.12), and the up lobe under an overhead panel by 0.93 of its cosine mean (limit 0.94) |
| A turn of 12 draws | 1.739 (-0.008) | 1.139 (-0.019) | The ease test fails: a new light takes twice as long to arrive |
| 32 arcs and a turn of 12 draws | 1.719 (-0.028) | 1.103 (-0.055) | 4 fail, those of both |
| 16 arcs | 1.736 (-0.011) | 1.076 (-0.082) | 5 fail: a place's light after a move is off by up to 0.62 of the brightest |
| No read after the first draw (a floor for the cost, not a form) | 1.718 (-0.029) | 1.062 (-0.096) | Not run |

So the built form is the cheapest form that passes. In the exit cabin, the whole read costs about 0.03 ms. The rest of the cost is the far field: the first bounce's sweeps carry three more channels, and the far store draws more surfaces. A cheaper read cannot save that part.

The forms that cost more, and what they buy:

- A step of one texel, with half the strip. The lines pass closer to the rims of near surfaces, so they lose less light there. The read alone took 0.345 to 0.463 ms in earlier builds, against 0.15 ms. It did not change a measured row enough to show in the tables.
- A larger inset of the far box. It keeps more of a surface that a grid move uncovers, but the walk's far light fell from 0.84 to 0.37 of the traced light with an inset of 5 m.
- The turned lines of the proposal below. They are the only form that brings the exit cabin's window light. Their cost is not measured.

## Why C loses the exit cabin's window light

The traced up lobe at the two cells at 2.4 and 3.4 m is 1.66 and 1.17, light straight from outside. The first fix of #197 gave 1.54 and 1.31, but it never had this light. Of it, 1.26 and 1.14 (82 to 87%) came along directions 26 and 30, toward +z, where the traced light is 0. That is the same leak as in the halls. So the gap between the first fix and design C is the leak, not window light. Both lose the window light, for the two causes below, and the first one is #205's.

The real light comes along directions 10, 14, 13, 9 and 11, toward -z and up. At 2.4 m (`results/pool.txt`):

| Direction | Traced | First fix | C | C with the cone's shape | True open share | T |
|---|---|---|---|---|---|---|
| 10 | 0.720 | 0.169 | 0.136 | 0.215 | 0.25 | 0.161 |
| 14 | 0.519 | 0.085 | 0.068 | 0.086 | 0.24 | 0.076 |
| 13 | 0.190 | 0 | 0 | 0 | 0.09 | 0 |
| 9 | 0.162 | 0.026 | 0.025 | 0.024 | 0.20 | 0.032 |
| 11 | 0.070 | 0 | 0 | 0 | 0.17 | 0 |
| All directions | 1.662 | 1.541 | 0.291 | 0.433 | | |

There are two causes:

1. T, the share of the cell's line along a direction that reaches the border, is below the cone's true open share (#205). The window covers part of each cone, and one line per direction misses it or catches only its edge.
2. The window shows the bright part of each cone (cone light about 40), and the sweep brings the mean of the whole cone at the border (22 to 24).

The light does not spread sideways enough to explain it: the sweep's lines leave the box within 1.2 to 2.2 m of the straight line.

With the exact open share in place of T (#205 alone, at its best), the two cells reach 1.061 and 0.769 with the cone's shape: 0.64 and 0.65 of the traced light. That passes the target of one half (0.83 and 0.59). But at 5.4 to 7.4 m the same change gives 2 to 6 times the traced light (`results/pool2.txt`).

### Proposal: turned lines (not built)

On each turn, each of the 32 directions sweeps along another part of its cone and takes the border's light of that part alone. The ease averages the turns. With exact lines, the share of the traced light for 1, 2 × 2, 3 × 3 and 4 × 4 parts per cone is (`results/pool3.txt`):

| Cell | 1 | 2 × 2 | 3 × 3 | 4 × 4 |
|---|---|---|---|---|
| Exit cabin 2.4 m | 0.00 | 1.27 | 0.89 | 1.25 |
| Exit cabin 3.4 m | 0.00 | 1.04 | 0.92 | 0.85 |
| Exit cabin 4.4 m | 1.05 | 2.17 | 1.99 | 0.72 |
| Exit cabin 5.4 m | 0.00 | 0.42 | 1.21 | 0.43 |
| Exit cabin 6.4 m | 0.01 | 0.30 | 1.08 | 1.56 |
| Exit cabin 7.4 m | 0.33 | 1.30 | 1.79 | 0.58 |
| Walk 2.9 m | 0.00 | 0.70 | 0.70 | 0.84 |
| Walk 3.9 m | 0.00 | 0.52 | 0.56 | 0.66 |
| Walk 4.9 m | 0.00 | 0.21 | 0.77 | 0.65 |
| Walk 5.9 m | 0.18 | 0.13 | 0.63 | 0.66 |
| Walk 6.9 m | 1.28 | 0.51 | 0.46 | 0.76 |

The orbit cabin reads 0.96 to 1.11 of the traced lamp light from 2 × 2 parts on, so it does not flood. The open risks: lag and flicker over the turns, the sweeps' own spread on the grid, and the taps' weights for each turned direction.

### The turned lines on the CPU (not built)

`build/turn.py` sweeps the dumps' exact lines on the CPU. A part of a cone travels along its own mean direction, keeps the cone's four taps and their transfers, and takes the turned direction's geometric shares. The border gives each part the light of its own directions. Two designs:

- Turns in time: every cone sweeps one part per turn of 6 draws. With the ease alone, a cell shows the newest part's estimate. With a window, it shows the mean of the last P parts' estimates, where P is the number of parts.
- Turns in space: neighboring cells take different parts in the same draw, by their coordinates across the cone's axis.

The share of the light straight from outside that the tracer gives (`results/turned_lines.txt`):

| Cell | Traced | C | Time, 2 × 2 | Time, 3 × 3 | Space, 2 × 2 | Space, 3 × 3 |
|---|---|---|---|---|---|---|
| Walk 2.9 m | 0.212 | 0.20 | 0.41 | 0.64 | 0.12 | 0.51 |
| Walk 3.9 m | 0.359 | 0.30 | 0.45 | 0.68 | 0.22 | 0.48 |
| Walk 4.9 m | 0.346 | 0.54 | 0.61 | 0.91 | 0.35 | 0.55 |
| Walk 5.9 m | 0.453 | 0.66 | 0.62 | 0.87 | 0.41 | 0.43 |
| Walk 6.9 m | 0.591 | 0.77 | 0.65 | 0.83 | 0.48 | 0.31 |
| Exit cabin 2.4 m | 1.676 | 0.18 | 0.40 | 0.35 | 0.25 | 0.04 |
| Exit cabin 3.4 m | 1.179 | 0.17 | 0.48 | 0.48 | 0.27 | 0.03 |
| Exit cabin 4.4 m | 0.470 | 0.30 | 1.02 | 1.25 | 0.66 | 0.07 |
| Exit cabin 5.4 m | 0.240 | 0.38 | 1.31 | 1.95 | 1.02 | 0.13 |
| Exit cabin 6.4 m | 0.084 | 1.88 | 1.67 | 1.78 | 1.91 | 0.35 |
| Exit cabin 7.4 m | 0.107 | 1.45 | 1.23 | 1.14 | 1.69 | 1.51 |
| Orbit cabin 2.5 to 6.5 m | 0.0003 | 1.23 to 1.34 | 1.02 to 1.09 | 0.98 to 1.01 | 0.85 to 1.10 | 1.34 to 1.78 |

The time columns are the settled values, the same with the ease and with the window. The space columns have no filter. The filter of the study averaged cells inside walls and the floor slab, so its values are left out here.

- The space design breaks the sweep. A sweep carries light from cell to cell, so a line that crosses cells of different parts mixes the parts' transport. In the exit cabin with 3 × 3 parts it loses almost all the window light.
- With the ease alone, the time design flickers when everything is settled. With 2 × 2 parts the up lobe on the walk's floor row changes by up to 0.40 of its settled value from one draw to the next, which is up to 14 levels of 255 at the walk's exposure (2.68 stops). With 3 × 3 parts it changes by up to 1.16, which is up to 68 levels. The window holds a settled cell exactly still.
- The largest step between neighboring up lobes on the walk's floor row is 0.30 with C, 0.32 (2 × 2) and 0.49 (3 × 3) with time, 0.21 (2 × 2) and 1.39 (3 × 3) with space, and 0.57 in the tracer.
- In the orbit cabin, the far store holds 0.0003 of the floor's up lobe. Earth gives the floor 0.65 to 0.68, all of it after a bounce (`build/earth.py`, `results/earth.txt`): 0.38 to 0.46 off surfaces inside the box and 0.19 to 0.30 off surfaces outside it. From the floor's up hemisphere, Earth itself is out of sight. So no form of the read or of the lines can bring Earth's light in. The far store would have to hold the light that Earth puts on the surfaces outside, and the near light would need Earth's light through the windows.
- The lamp housing's underside on the walk reads 201 with C, where the tracer gives 137. Along its normal, the light straight from outside is 0.058 in the tracer and 0.233 with C (4.0 times). With turns in time it is 0.197 (2 × 2) and 0.091 (3 × 3) (`build/turnh.py`, `results/turned_lines_housing.txt`). So the cone's spread gives the housing four times the far light that it should get, and 3 × 3 parts remove most of that excess. The study does not show how much of the 201 this part is.

## How much far light the far store can give a border place

The walk's border, the exit cabin's window pool and #197's far pixels all read the far store by place (THE LINE in `far_light.glsl`). A line that passes behind a surface that the eye sees ends on that surface, and the light beyond it is lost. This study asks how much light any far store of the same light could give, and whether a second layer would get it. It runs on the CPU only, on the frozen walk at frame 30 (w30) and the exit cabin (`bound/bound.py`, `bound/bdiag.py`, `bound/cread4.cpp`, the `lay` and `prgb` modes of `tools/pt.cpp`).

![The straight read at each place against the traced light](bound/straight-read.svg)

### The reads

Each line runs from a place on the outer grid's face outward. 64 lines per cone at every border place, 2.1 million lines per scene.

| Read | What it gives a line |
|---|---|
| Exact | The path tracer's full path along the line, all bounces (`prad`) |
| Today | The engine's read of a far store of one surface per direction (`cread4`, 1 layer). The store is traced at 128 texels a side with the far box's inset and strip, and each texel holds the surface's glow and direct light plus THE SURROUNDINGS (`face_light.glsl`) |
| Oracle | The line's own first surface, with the light that the far store would hold for it: glow, direct light and THE SURROUNDINGS. No store of the same light can give more |
| Deep, as specified | Two layers per direction: the first surface with the distance of its back, and the next surface behind the back that faces the eye. A line goes on when it passes beyond the first surface's back (Mara, McGuire, Nowrouzezahrai and Luebke, HPG 2016) |
| Deep with an outline test | As specified, but a line goes past a surface only when the last step's texel showed a surface at least twice as far: it went behind an outline, not into the surface |
| Deep with every back | As specified, where a surface that has no back face in the mesh gets one 0.5 m behind its front |

For each read, the difference from the exact light splits in two per line: the lost light (the read is below the exact light) and the misplaced light (the read is above it). Both are given as shares of the exact light, or of the traced light at a place.

The tracer has no sky, so the sky is black in every read. The oracle's direct light matches the direct light of the study's earlier exact border (`turn.py`, `exact()`) to 1.000 in both scenes.

### Over every border line

| Read | w30: read / lost / misplaced | Exit cabin: read / lost / misplaced |
|---|---|---|
| Today | 0.882 / 0.431 / 0.313 | 0.907 / 0.251 / 0.159 |
| Oracle | 0.933 / 0.072 / 0.005 | 0.986 / 0.053 / 0.040 |
| Deep, as specified | 0.575 / 0.487 / 0.062 | 1.661 / 0.293 / 0.954 |
| Deep with an outline test | 0.617 / 0.447 / 0.065 | 0.920 / 0.239 / 0.159 |
| Deep with every back | 0.603 / 0.479 / 0.082 | 1.671 / 0.297 / 0.968 |

On the walk's two lit directions, today's read is near the exact sum and wrong line by line: d14 reads 1.105 of the exact light with 0.558 lost and 0.664 misplaced, and d10 reads 1.092 with 0.307 lost and 0.399 misplaced. The oracle loses 0.05 and misplaces 0.003 on both.

### At the walk's cells and the near floor

"Straight" reads each place's own lines where they leave the box: 512 lines per cone, each weighted by its own cosine, and a line counts when the place sees out along it. It has no sweep and no cone shape. Its exact column checks it against the traced light from outside the box at the same point (0.82 to 1.16). The floor patches are read at their mean floor point, 5 cm off the floor.

| Place | Exact | Today (lost, misplaced) | Oracle (lost, misplaced) | Deep (lost, misplaced) | Outline test | Every back (lost, misplaced) |
|---|---|---|---|---|---|---|
| Walk 2.9 m | 0.83 | 0.11 (0.75, 0.02) | 0.83 (0.01, 0.00) | 0.23 (0.72, 0.11) | 0.16 | 0.34 (0.66, 0.17) |
| Walk 3.9 m | 1.09 | 0.38 (0.73, 0.03) | 1.06 (0.03, 0.00) | 0.36 (0.79, 0.06) | 0.40 | 0.44 (0.70, 0.06) |
| Walk 4.9 m | 1.10 | 0.15 (1.01, 0.05) | 1.09 (0.01, 0.00) | 0.24 (0.99, 0.13) | 0.15 | 0.40 (0.86, 0.16) |
| Walk 5.9 m | 1.02 | 0.15 (0.91, 0.05) | 1.01 (0.01, 0.00) | 0.21 (0.88, 0.08) | 0.16 | 0.30 (0.81, 0.10) |
| Floor, left | 0.93 | 0.96 (0.17, 0.20) | 0.97 (0.08, 0.12) | 0.95 (0.32, 0.34) | 0.96 | 0.94 (0.32, 0.33) |
| Floor, middle | 0.98 | 1.02 (0.25, 0.29) | 0.96 (0.11, 0.09) | 3.46 (0.33, 2.81) | 1.02 | 3.44 (0.34, 2.80) |
| Floor, right of the line | 1.16 | 1.34 (0.16, 0.34) | 1.31 (0.03, 0.18) | 2.94 (0.17, 1.95) | 1.34 | 3.06 (0.17, 2.07) |
| Exit cabin 6.4 m | 0.95 | 1.47 (0.18, 0.70) | 1.51 (0.06, 0.62) | 3.55 (0.35, 2.95) | 1.46 | 4.75 (0.35, 4.15) |
| Lamp housing's underside | 0.82 | 1.35 (0.10, 0.63) | 0.82 (0.01, 0.00) | 1.15 (0.11, 0.44) | 1.15 | 1.04 (0.08, 0.30) |

"Swept" puts each read's border light (the mean of a cone's 64 lines at a place) through the CPU sweep with the dump's weights (`turn.py`, `sweepW`), and reads the cells' up lobe with an even shape in each cone, as in the tables above. The housing reads along its normal.

| Place | Exact | Today (lost, misplaced) | Oracle | Deep | Outline test | Every back |
|---|---|---|---|---|---|---|
| Walk 2.9 m | 0.180 | 0.055 (0.149, 0.024) | 0.179 | 0.063 | 0.066 | 0.108 |
| Walk 3.9 m | 0.280 | 0.086 (0.232, 0.038) | 0.279 | 0.099 | 0.103 | 0.162 |
| Walk 4.9 m | 0.525 | 0.161 (0.437, 0.073) | 0.523 | 0.184 | 0.191 | 0.294 |
| Walk 5.9 m | 0.670 | 0.203 (0.562, 0.095) | 0.668 | 0.232 | 0.239 | 0.359 |
| Floor, left | 0.188 | 0.155 (0.066, 0.033) | 0.205 | 0.189 | 0.161 | 0.200 |
| Floor, middle | 0.946 | 0.779 (0.299, 0.132) | 0.996 | 0.965 | 0.810 | 1.011 |
| Floor, right of the line | 0.629 | 0.526 (0.217, 0.114) | 0.691 | 0.704 | 0.564 | 0.763 |
| Exit cabin 6.4 m | 2.253 | 1.107 (1.712, 0.567) | 2.608 | 1.598 | 1.129 | 2.303 |
| Lamp housing's underside | 3.612 | 2.898 (2.270, 1.556) | 3.568 | 1.316 | 1.772 | 2.780 |

`results/bound-w30.txt` and `results/bound-cabin.txt` have the lost and misplaced light of every read, and the JSON files beside them have every number.

### What the numbers show

- **The far store's light is right.** The oracle gives 0.93 to 0.99 of the exact light over every border line, and 0.83 to 1.09 of the traced light at the walk's cells. A store that holds glow, direct light and the surroundings loses only the bounces beyond that.
- **The walk loses its light to one thin surface.** At the cells at 3.9 and 4.9 m, 75 to 86% of today's lost light ends on one surface about 10.5 m ahead of the eye, at the opening (`results/bound-diag.txt`). Where it has a back, it is 0.11 to 0.40 m thick, and only about half of its texels have a back. The line's true first surface is the sunlit outside, 18 to 21 m past the place, with a radiance of 178. Today's read gives such a line 0.02. Over the four cells, 0.38 to 0.50 of the lost light ends on a surface with no back face in the mesh, and 0.42 to 0.59 ends past a surface's back.
- **The near floor's window lines are not lost in the read.** Read straight, today gives the three patches 0.96, 1.02 and 1.34 of the traced light, with lost and misplaced light of similar size. The window pool's loss is in the sweep: with the exact border, the sweep carries 0.19 of the traced light to the left patch, 0.95 to the middle one and 0.63 to the right one.
- **The sweep bounds every source.** With the exact border, the sweep carries 0.18 to 0.67 of the traced light to the walk's cells. A perfect source would lift the walk's mean swept share from 0.13 (today) to 0.41.

### The deep store

A second layer does not pay. Read straight, the walk's mean rises from 0.20 (today) to 0.26 as specified, 0.22 with the outline test and 0.37 with a back on every surface. The oracle gives 1.00. In the exit cabin, the deep store misplaces 0.95 of the exact light over every border line, and gives the middle floor patch 3.46 and the cell at 6.4 m 3.55 of the traced light.

There are two causes:

1. **Backs are missing.** In w30, only 0.30 of the store's first surfaces have a back face before the next surface that faces the eye. The surface that ends the walk's lines has a back in about half of its texels. Such a surface stands solid to infinity in a store of two layers.
2. **The read cannot tell passing behind from passing through.** The first step at which a line lies behind the thin surface puts it a median of 8 to 17% of the surface's distance past it: about 1 m past a 0.1 to 0.4 m wall. A line that went into the wall and a line that went behind it look the same at that step. A deep store that lets such lines on lets them through the cabin's walls as well. That is the cabin's misplaced light, and a back on every surface makes it worse (4.75 at 6.4 m). The outline test stops the leak, and it stops the walk's gain with it.

**Source situation.** Mara, McGuire, Nowrouzezahrai and Luebke built the deep G-buffer for screen-space global illumination: ambient occlusion, one-bounce radiosity and mirror reflections, from a two-layer buffer at the camera's own view, 1080p. The paper reports about 5 ms for those effects at 1080p on a GeForce GTX 980, and builds the layers in one geometry pass, 2 to 8 times faster than depth peeling. Its second layer is the nearest surface at least a minimum separation behind the first, not the surface behind the first one's back. Its quality target is a stable, plausible approximation of light near what the camera sees. I did not check its filtering in the full text. Ours differs on each point. The store is 6 faces of 128 texels from the eye. The lines start at places 9 to 16 m from the eye. The bar is that a line ends on the right surface, because a leak is worse than lost light. Most of what our lines miss lies behind a thin wall that has no back in the mesh. So the technique's own situation is not ours, and the measurement above agrees.

**Cost of a second layer (an estimate, not measured).** The second layer needs the far store's surfaces drawn twice more (the back faces, then the second surface), a light pass for the second surface, twice the store's memory and a second test in each step of the read. When #208 began to draw the far store's surfaces behind the near ones, the environment faces cost 0.055 ms more on the deck and no measurable time in the exit cabin. Two more such draws give about 0.11 ms on the deck. The light pass over 6 × 128² texels and the second test in the read (the whole read costs about 0.03 ms in the exit cabin) add perhaps 0.01 to 0.03 ms. So a second layer would cost about 0.12 to 0.15 ms on the deck and less in the exit cabin.

### The misplaced light and #208's excesses

- **Exit cabin, 6.4 m.** Read straight, today gives 1.47 of the traced light, with 0.70 misplaced. The oracle gives 1.51 with 0.62 misplaced, and the oracle without the surroundings 0.83 with none. So THE SURROUNDINGS cause most of this excess, not the lines' geometry. The surfaces are the cabin's far end beyond the box, about 16 m out along +z, with an albedo of 0.32, facing the eye. Their own light is 0.02 to 0.03, and the eye's irradiance gives them 2.06 more. The eye stands in the sunlit part of the cabin, so the rule lights the cabin's dark far end with the window's light. Swept, today gives 1.11 at this cell with 0.57 misplaced. The CPU sweep with an even cone shape does not reach the engine's 2.06 there, so this study does not explain the whole excess.
- **The lamp housing.** Read straight, today gives 1.35 with 0.63 misplaced, and the oracle 0.82 with none: here the misplaced light comes from the lines' geometry. But the sweep with the exact border already gives the housing 3.61 of the traced light, against the engine's 4.0. So the housing's excess comes from the sweep's spread. The read's misplaced light (1.56 swept) is less than its lost light (2.27) there.
- **The three border places at 21 to 27.** The study of #205 found them in the parts of d14 on the GPU. Over whole cones, today's read misplaces 0.66 of the exact light on d14's border places. At the walk's cells, the misplaced light is only 0.02 to 0.05 of the traced light, because the sweep carries little of it there.

## Design D: the far light read at each cell's own exit place

Design C sweeps the far radiance through the volume: each cone's border light (the border table, read by place) goes inward with the sweep's weights. Design D sweeps only the transmission and reads the far radiance by place, as #197's pixels do:

    far lobe n of cell c = Σ_d T_d(c) · B(exit(c, d), d, n)

- `T_d(c)` is the share of cone d's lines from cell c that reach the box's border: the sweep of a border of ones, which main's field already holds in w (#191).
- `exit(c, d)` is the point where the line from c's center along cone d's axis leaves the box.
- `B(p, d, n)` is the border table: the lobe n of cone d's 64 lines at border place p, each line weighted by its own cosine to n. A cell reads it bilinearly between the four border places around the exit point. A place that cone d does not enter through gets weight 0, and the other weights are renormalized.

A third form came out of the halls' result. DX is D, but the sweep also carries T_d times the border place's position (three more channels). Divided by T_d, that gives the mean exit point of the lines that get out. DX reads B where the direction to that mean point leaves the box.

All three run on the CPU with the engine's swept T_d and the dump's weights (`dee/dee.py`, `dee/halls_dee.py`). "Straight" is the read of each place's own lines from the study above. Every value is a ratio to the traced light from outside the box at the same place, and every read uses today's far store unless the table says otherwise. The floor patches read C, D and DX in the up lobe and the traced light along the patch's normal, as above. These swept values weight each line by its own cosine, so they differ a little from the even cone shape of the table above (walk 2.9 m: 0.039 here, 0.055 there).

![C, D and DX at each place, today's far store](dee/dee-places.svg)

![The far light inside the closed hall hall30](dee/dee-halls.svg)

### At the places

| Place | Straight | C | D | DX | C, exact border | D, exact border | DX, exact border |
|---|---|---|---|---|---|---|---|
| Walk 2.9 m | 0.108 | 0.039 | 0.080 | 0.072 | 0.132 | 0.022 | 0.217 |
| Walk 3.9 m | 0.380 | 0.061 | 0.045 | 0.115 | 0.208 | 0.059 | 0.341 |
| Walk 4.9 m | 0.147 | 0.113 | 0.109 | 0.224 | 0.392 | 0.275 | 0.651 |
| Walk 5.9 m | 0.154 | 0.139 | 0.241 | 0.299 | 0.504 | 0.649 | 0.860 |
| Floor, left | 0.956 | 0.217 | 0.268 | 0.209 | 0.292 | 0.322 | 0.222 |
| Floor, middle | 1.023 | 1.127 | 1.217 | 1.082 | 1.464 | 1.388 | 1.170 |
| Floor, right of the line | 1.340 | 0.725 | 0.686 | 0.686 | 0.928 | 0.707 | 0.738 |
| Exit cabin 6.4 m | 1.470 | 1.223 | 2.549 | 1.197 | 2.479 | 2.511 | 2.490 |
| Lamp housing's underside | 1.348 | 0.714 | 0.789 | 0.724 | 0.326 | 0.433 | 0.433 |
| Orbit cabin floor, 5 cells | 0.002 to 0.003 | 0.003 to 0.004 | 0.003 to 0.004 | 0.003 to 0.004 | 1.22 to 1.57 | 0.87 to 1.67 | 0.84 to 1.64 |

### In the closed halls

The truth inside a closed hall is 0. The table gives the far lobe over the 1 m cells inside the hall, all six sides.

| Hall | C: mean, largest | D: mean, largest | DX: mean, largest |
|---|---|---|---|
| hall17 (inside the box) | 0, 0 | 0, 0 | 0, 0 |
| hall30 | 0.0043, 0.50 | 1.90, 7.01 | 0.017, 2.84 |
| hall40 | 0.0042, 0.50 | 1.90, 7.01 | 0.017, 2.84 |
| hall30, turned 30° | 0.0073, 0.51 | 1.90, 7.01 | 0.019, 2.84 |
| hall30 with nearest-place reads | 0.0043, 0.50 | 1.87, 8.57 | 0.020, 4.07 |

The brightest lobe of hall30's border table is 6.74, so D's largest cell gets more far light than any border place gives. hall30 and hall40 are the same inside the box, because both halls' walls lie outside it.

The cause is the axis. The hall is 4 m tall inside an 18 m box, so most of the border lies above or below it, where the border places see the lit outside. A cell inside the hall has a T_d of 0.25 on average (the sum over the 32 cones is 8.19), and the cone's near-horizontal lines earn it, because only they stay inside the hall to the box's face. The cone's axis tilts 17° or more off the horizontal, so from most cells it leaves the box under the floor or above the ceiling. Of D's far light inside hall30, 87% comes from axis exits outside the hall's slab (|y| ≥ 2 m). DX moves the read to the mean exit of the lines that get out, and that cuts the mean to 0.017. But the sweep spreads T_d times the position too, so the mean exit still lies outside the slab in places: 63% of DX's light comes from such exits. Nearest-place reads do not help, so the bilinear blend across the slab's edge is not the cause.

### What the numbers show

- **D leaks into a closed room.** Inside hall30 it gives 440 times C's mean far light, and its largest cell exceeds the border's brightest lobe. By the rule that a leak there rules D out, D is out.
- **DX leaks less, but still more than C.** Its mean is 4 times C's and its largest cell 5.6 times. The sweep's spread of the exit position is the cause, and it is the same spread that carries C's radiance.
- **D also makes the exit cabin's excess worse.** At 6.4 m, D gives 2.55 of the traced light against C's 1.22. D's misplaced light there is 0.73 against C's 0.43.
- **No form fixes the walk.** With today's store, C, D and DX give the walk's cells 0.04 to 0.30 of the traced light. The read by place itself gives only 0.11 to 0.38 there (the thin wall above). With the exact border, DX lifts the walk most (0.22 to 0.86, against C's 0.13 to 0.50), but the store, not the spread, holds the walk's loss.
- **Elsewhere the three agree.** On the near floor and the lamp housing, C, D and DX lie within 0.14 of each other. On the orbit cabin's floor, all three read about 0.003 from today's store. So the window's light is lost there, and nothing floods.

### THE SURROUNDINGS: direct light only

"Direct only" removes THE SURROUNDINGS from the store. Each texel then holds its surface's glow and direct light only. "Lost" and "misplaced" are shares of the exact light over every border line, and of the traced light at a place.

| Over every border line | Today: read / lost / misplaced | Direct only: read / lost / misplaced | Oracle, direct only |
|---|---|---|---|
| Walk (w30) | 0.882 / 0.431 / 0.313 | 0.877 / 0.433 / 0.309 | 0.928 / 0.073 / 0.001 |
| Exit cabin | 0.907 / 0.251 / 0.159 | 0.824 / 0.285 / 0.110 | 0.904 / 0.096 / 0.000 |
| Orbit cabin | 0.777 / 0.231 / 0.008 | 0.777 / 0.231 / 0.008 | 0.817 / 0.183 / 0.000 |

| Place, swept as C | Today | Direct only | Misplaced, today then direct only |
|---|---|---|---|
| Exit cabin 6.4 m | 1.223 | 0.866 | 0.425, 0.078 |
| Floor, left | 0.217 | 0.203 | 0.025, 0.012 |
| Floor, middle | 1.127 | 1.075 | 0.110, 0.064 |
| Floor, right of the line | 0.725 | 0.665 | 0.092, 0.040 |
| Walk cells | 0.039 to 0.139 | 0.037 to 0.133 | 0.021 to 0.079, 0.019 to 0.074 |
| Lamp housing | 0.714 | 0.707 | 0.442, 0.435 |
| Orbit cabin floor | 0.003 to 0.004 | 0.001 to 0.002 | 0 |

- **The misplaced light that goes away.** At 6.4 m in the exit cabin, the misplaced light falls from 0.43 to 0.08 of the traced light, and the read falls from 1.22 to 0.87. Read straight, it falls from 1.47 to 0.80. This is the excess of #208 that the study above traced to THE SURROUNDINGS.
- **The light that is lost.** The near floor loses 0.01 to 0.06 of its traced light, the walk 0.006 at most, and the housing 0.007. Over every border line, the exit cabin loses 0.08 of the exact light and the walk 0.005. The orbit cabin loses nothing, because its eye map is nearly black (mean luma 0.0006): the eye sits in the dark cabin.
- **The light that falls on shadowed surfaces.** A line whose first surface has no direct light carries 0.011 of the exact light in the exit cabin, 0.020 in the walk and 0.178 in the orbit cabin. With THE SURROUNDINGS, the oracle gives these lines 2.86, 0.17 and 0.00 of their exact light, and with direct light only it gives 0. In the orbit cabin, that light is the earthshine on the ship's hull beyond the box, and the store loses it with or without THE SURROUNDINGS.
- **Shadowed outdoor ground lit by the sky is not measured.** The tracer has no sky, so none of these scenes has it. Direct light only would leave such ground black beyond the box, where THE SURROUNDINGS now gives it the sky's light from the eye's place. A scene with sky and a far shadow is the test before this change ships.

**A place-correct term, tried on the CPU.** Each far surface gets its albedo times E/π from 16 cosine lines from its own place, read by place in the store of direct light. It fails. Over every border line it raises the misplaced light: from 0.309 to 0.428 in the walk, from 0.110 to 0.185 in the exit cabin, and from 0.008 to 0.205 in the orbit cabin. On the orbit cabin's floor it gives 10 to 18 times the traced light. One cause shows in the orbit cabin: from points on the Earth, hundreds of kilometres from the eye, the lines end on the Earth's own lit texels. I have not separated that from other causes. Its cost (an estimate): 6 × 128² texels × 16 lines × up to 128 steps is about 0.2 to 0.4 ms. At 64² texels per face and 8 lines, about 0.03 to 0.05 ms. Do not build it in this form.

### Cost of D against C (an estimate, not measured)

- **C** sweeps a half4 far channel beside the field: each tap reads it, and each cell writes it. The filter reads one far value per cone. After #92, these far channels cost about 0.03 ms in the exit cabin on aleph: #208 added 0.102 ms to the light volume pass, mostly in these channels, and #92 cut the sweeps to 0.35 to 0.4 of their time.
- **D** drops the far channels. T_d is already in the field's w. The filter adds a read of the border table per cone. The exit place of each cell and cone is fixed relative to the box, so it is pure geometry. The table holds 32 cones × about 1,030 entered places × half4, about 260 KB, which stays in the L2 cache. With hardware bilinear filtering (the places that a cone does not enter filled from their entered neighbours), that is 14,024 cells × 6 sides × about 20 cones, about 1.7 million fetches: about 0.005 to 0.01 ms. With four loads by hand for the exact entering rule, about 0.01 to 0.03 ms. So D costs about 0 to 0.025 ms less than C.
- **DX** keeps three sweep channels (T_d times the position) in place of C's three, and adds D's table reads. It costs about the same as C plus 0.005 to 0.03 ms.

## Faults found on the way

- The turned closed hall leaks through the taps or the planes (above), and so does near light with the ground 10 cm below the floor (3.5137851 in the base too). Both belong with #200.
- #205's roof case got worse: the up lobe over E under a roof at 2.5, 3.5 and 5 m is 0.41, 0.72 and 0.91 in the base, and 0.17, 0.69 and 0.87 with C.
- A near light in open space: at 14 m, the high band reads 1.58 and the low band 1.47 of the exact value. Far out, 0.94 to 1.00.
- A room across the border, seen from outside: with white walls, its floor takes 0.43 of the sky's light (0.61 before). With the surroundings term off it takes 0, so the surroundings term (face_light.glsl, THE SURROUNDINGS) is the whole cause. An idea, not built: give the surroundings term only to the surfaces that the eye really sees.

## The tools of the build

`build/` holds the scripts and their results. They read the dumps of `tools/dump.patch` as the scripts of the diagnosis do, with `$S/c208` and `$S/g208` as the folders of the base's and C's stills. `tools/pt.cpp` has a mode `far` that traces the far light alone.

| Script | Result |
|---|---|
| `band.py` | `results/band.txt`, the floor at the hand-over |
| `pool.py`, `pool2.py`, `pool3.py` | `results/pool*.txt`, the exit cabin's window light by direction, the ceilings, the turned lines |
| `black.py`, `strip.py` | `results/black.txt`, `results/strip.txt`, the inset and the strip rule |
| `before_after.py` | `results/before_after.txt`, the volume against the tracer |
| `housing.py` | `results/housing.txt`, the lamp housings of the walk |
| `final_pictures.py` | The pictures |
| `mutants.py`, `mutants-run.sh` | The shader mutants: `mutants-run.sh <name>` copies the tree, changes it and runs the far tests |
| `turn.py`, `turnlib.py`, `turnpost.py` | `results/turned_lines_runs.txt`, `results/turned_lines.txt`, the turned lines in time and in space |
| `turnh.py` | `results/turned_lines_housing.txt`, the housing's underside along its normal |
| `earth.py` | `results/earth.txt`, where the orbit cabin's floor gets Earth's light. The tracer's mode `prad` gives the full path's light along a ray |

## Pictures of the diagnosis

Left: the base. Right: the same frame with its indirect diffuse light replaced by the path-traced light of all bounces. The grain on the right is the tracer's noise.

| Scene | Exposure in stops | What to look at |
|---|---|---|
| ![The orbit cabin](pictures/orbit-cabin.png) | 4.10 left, -1.60 right | Earth, below the cabin, lights it blue through the windows. The right side would be white at the left side's exposure |
| ![The walk at frame 30](pictures/walk-frame-30.png) | 4.04 | The floor near the camera and the walls |
| ![The exit cabin](pictures/exit-cabin.png) | 0.00 | The far wall and floor of the base are far too bright, from the map at the eye (#197) |

## The tools

Set `S` to a work folder. The scripts read `$S/pt8/dump/<scene>`, where the scene is `orbitcabin`, `w30` (the walk's frame 30) or `cabin` (the exit cabin), and they expect the tracer's binary as `$S/pt8/pt`.

1. Apply `tools/dump.patch` to a tree and build the demo in Release.
2. Run the scene's still script with `TERTIUS_DUMP_VOLUME=<folder> TERTIUS_DUMP_RAW_FRAMES=23 TERTIUS_DUMP_SCENE=1` and `--exposure 0 --in-flight 1`.
3. Build the tracer in the dev shell: `g++ -O3 -ffast-math -fno-finite-math-only -std=c++20 -pthread -o pt pt.cpp`.

| Script | Result |
|---|---|
| `lobes_by_surfaces.py`, `lobes_by_place.py` | The up lobes by number of surfaces, and by where the light comes from. The second one also reads a dump with the border light set to 0 from `$S/pt8/nob` |
| `causes.py` | The table of causes, from the results of the others |
| `planes.py`, `far_store.py`, `pixel_read.py`, `passes.py` | One stage each |
| `read_by_place.py`, `ceiling_by_place.py`, `seen_from_the_eye.py` | The prediction of the first build |
| `pictures.py` | The pictures |
| `bound/bound.py <scene>`, `bound/bdiag.py <scene> <cell>`, `bound/chart.py` | How much far light the far store can give a border place: `results/bound-*.txt` and `.json`, `results/bound-diag.txt`, `bound/straight-read.svg`. They run from `$S/pt8` beside the scripts of `build/` and `border/`, and need `bound/cread4.cpp` built there as `cread4` (`g++ -O3 -fopenmp -std=c++20`). The tracer for these numbers was built with `g++ -O3 -std=c++20 -pthread`, and it needs the `lay` and `prgb` modes of `tools/pt.cpp` |
| `dee/dee.py <scene>`, `dee/halls_dee.py`, `dee/halls_near.py`, `dee/chart2.py` | Design D and DX against C, and THE SURROUNDINGS with direct light only: `results/dee-*.txt` and `.json`, `dee/dee-places.svg`, `dee/dee-halls.svg`. `dee.py` runs beside `bound.py`. The hall scripts read the GPU far stores of the halls' dumps in `$S/pt8/dumpc/i1.0/<hall>` with `turn.py` and `c2.py` |

`results/` holds the output of each script.
