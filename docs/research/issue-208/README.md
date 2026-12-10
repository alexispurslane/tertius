# Where the light volume loses its light (#208)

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

`results/` holds the output of each script.
