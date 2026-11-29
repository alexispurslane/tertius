# Light-volume walls: issue #47

This folder records issue #47, "keep a wall's two sides apart in the directional light volume". The design is the wiki
page light-volume-walls. Part 1 built a prototype behind the research switch `TERTIUS_LIGHT_VOLUME_WALLS=1`, and the
sections after "Part 2" record it. Part 2 removed the switch, so the walls are the only model, and settled the sending
rule. ARCHITECTURE.md, section "Directional light volume", describes the result.

Terms used below:

- **Reference point**: the point of a cell where the volume holds the cell's light for each direction. It is 17/32 of
  the cell along each axis.
- **Link**: what one sweep tap passes from an upwind cell's reference point to the destination point. A link has a pass
  share (the share of the upwind light that gets through), the shown light (the light of the plates that face the
  destination and lie between), and a dark share (the part that a plate stops and that shows nothing).
- **Plate**: one surface bucket of a cell read as a flat piece: its mean normal, its mean point (the new `moment` store
  divided by its area) and its area.
- **Reader**: a cell face with surface. Under the switch, it reads its incident light at its own plate's mean point,
  1/64 cell in front of the plate.

## Part 3: the decision to park the walls (2026-11-29)

The parent decided NO-GO for the walls as built, on three inputs. The branch is parked, and #47 goes on with the fallback
(candidate C of docs/research/volume-cell-limits/README.md). Every take below ran on main's own build
(captures/issue47/main-tree, 4163e5a3b) or on an export of the branch's head 3b4b2e8e3 with its own git, with the fixed
shuttle (sha256 5fa69fb0be66) of the shared content root, unless a line says "old shuttle" (796463e0bfdf). Each take's
folder held a take.txt with the tree, the commit, the content root, the shuttle's hash and the exposure
(`tools/take.sh`).

1. **The gain on the user's content** (`tools/gain/`, `tools/gain_regions.py`, `runs/part3-gain-*.txt`). A scouting take
   of all 12 shots of demo-exit found no visible change in the station's rooms (at most 1 to 3 levels). The timing deck
   darkens by 9 levels over the frame, its floor in front by 30 of 72; the station doorway darkens by 2. No region gets
   brighter, so the washes and corners that the tests measure (0.95 against main's 0.45, 0.88 against 0.39) do not show.
   With the fixed shuttle, the cockpit at 1:41 changes by 2 levels or less except the overhead panel (−17), the right
   wall (−7) and the canopy (−6) (`runs/part3-cockpit-fixed-pair.txt`; old shuttle: `runs/part3-cockpit-old-shuttle-pair.txt`).
2. **What the removed light was** (`tools/replay/regions3.py`, `regions3_probe.py`, `deck_floor_split.py`,
   `deck_floor_senders.py`; `runs/part3-cockpit-*.txt`, `runs/part3-deck-*.txt`). In the cockpit's three regions, main
   carries light through the cabin floor, the hull skin, a canopy strut or a panel: false light. On the deck's floor in
   front, 4% of main's volume light comes through the door and the branch keeps it. An adjoint of main's sweep splits the
   light from above by its sending plate: 82% comes from three lit undersides of the cabin's front ceiling frame. Two of
   them are sent by no stored link (#59's class). Weighted by the pass share of each plate's straight line to the floor,
   about 40% of the floor's lost light is real (lost by #59's rule), 43% is false, and 17% is not resolved.
3. **The cost** (`tools/link-price/`, `runs/part3-exp-*.log`; deck at 1920 × 1080, tree 7fdbf7b57). The link pass costs
   about 3.25 ms on the Mac (frame span 132.05 ms against 128.80 ms with the pass emptied); the plate pass 0.03 ms.
   Without atomics: no faster. One invocation per link slot (X1): 2.62 ms. X1 plus a skip of empty cells in a link's box
   (X2): 2.90 ms. The deck's frame holds 1,037,562 plate tests in the link pass, 99,677 of 364,624 link slots with surface
   and 2,431 occupied cells. The bar (the volume at most 1.0 ms over main's 3.93 ms) leaves about 0.57 ms for all link work.

## Part 2: the final model

Part 2 merged main (#22, #42, #49 and main's shuttle) and made these changes:

- The walls are always on. The reference point is 33/64 of a cell. No research flag is left.
- The plate pass (`volume_plates.comp`) decides each plate's rectangle once per frame by rule R1b: an edge on a cell
  border stays; an edge inside the cell moves onto the plane of another plate of the cell within one capture sample,
  first the nearest plate that meets it by sides, else the nearest.
- The link pass (`volume_link.comp`) builds the links once per frame and stores them. `volume_link_check.comp` checks
  the store on demand: 0 wrong links at every cell size.
- The sending rule is (e), below.
- #49's `incidentAcrossFace` had no caller left. `incidentAtReader` in `volume_filter.comp` replaces it.

### The sending rule

A plate sends its own light along a link. Five rules were tried in the CPU replay (`tools/replay/replay.py`) and on the
GPU:

| Rule | A plate sends its light to the link's end when | Dropped because |
|---|---|---|
| (a) old | the path meets its rectangle, hidden by the plates nearer the end | a closed box's lit inner face showed its light outside (needed `visibleAfter`) |
| (b) D1 | as (a), and "shown by a link" decides per plate | it did not fire: "shown" is per plate, not per direction |
| (c) | the path crosses its plane from behind to front inside its cell, by its area share times what its place sees of the end | the slanted wash fell to 0.64 |
| (d) footprint | by the share of a one-cell square around the crossing that its rectangle covers | it moved light half a cell sideways (strips' ratio 1.12, 462 links with more than 3 senders) |
| (e) | as (c), but the crossing must lie inside the cell only on the plate's two other axes (its column); a link's sent shares sum to at most 1 | kept |

The replay matched the GPU in every column that it could answer. It predicted the slanted wash under (e) at 0.775, and
the GPU gave 0.776 to 0.781.

### The matrix

GPU values at the cell sizes 0.25 / 0.5 / 1 m (`runs/part2-matrix-c-values.txt`, `runs/part2-matrix-e-values.txt`).
Main is the head before #47 (the "Off" column below). (a) is part 1 after the repair of `linkTo`. (c) equals (e) in
every row but the slanted wash.

| Test | Main | (a) | (c) | (e) |
|---|---|---|---|---|
| Wash along a wall | 0.454 to 0.458 | 0.972, 0.916 | as (e) | 0.952 / 0.945 / 0.948 |
| Wash along a slanted wall | 0.422 to 0.427 | 0.797 to 0.802 | 0.641 to 0.648 | 0.776 / 0.780 / 0.781 |
| Corner of two walls | 0.387 to 0.390 | 0.912 to 0.966 | as (e) | 0.884 / 0.878 / 0.879 |
| Wall's end | 0.483 to 0.522 | 0.766, 1.021 | as (e) | 0.880 / 0.970 / 0.974 |
| Behind a wall's end / front | 0.052 to 0.057 | 0.099 to 0.138 | as (e) | 0.114 / 0.128 / 0.128 |
| Closed box, worst cell face read outside | 0.16 to 0.51 | 3.0e-5 | as (e) | 1.8e-4 |
| Strips with white / alone (#42) | not recorded here | not recorded here | as (e) | 1.072 |
| Small emitter across open air | 1.095 | 0.910 | as (e) | 1.095 |
| Mirrored emitter, border / middle | 1.40 or 1.30 / 1.0 | 0.851 / 1.0 | as (e) | 0.851 / 1.0 |
| Grid moved by one cell, largest change between frames | about 0.011 | about 0.0013 | as (e) | 0.0018 / 0.0016 / 0.0017 |
| Wall across a reference point, largest step | 0.0099 | 0.030, 0.065 | as (e) | 0.051 / 0.053 / 0.052 |

The slanted wall: (a) 0.797 to 0.802, (c) 0.641 to 0.648, (d) not measured on the GPU (its replay lobe was 2.75
against (a)'s 2.862, so about 0.77), (e) 0.776 to 0.781, main 0.422 to 0.427.

The wall across a reference point steps once, in the frame where the wall's plane passes the reference points of its
cells (x 1.50 to 1.52 cells, reference at 1.516), and the links from them stop sending its light.

Links with more than three sending plates: 1 in the slanted wash under (e), 0 under (c). Its four plates send 0.688,
0.208, 0.052 and 0.052 after the cap. The store keeps the three largest, so the link loses 0.052 of its sent light.

### The read of the restraint tests

Two tests of #42 compared two scenes with the camera at x 0.05 and x 0.2 m, and read the screen's center pixel of a
receiver that was centered on the camera. So the two scenes read points 0.15 m apart, and the red falls by about 5% over
that distance. Both tests now read one world point, x 0.125, and only the camera moves. The bounds did not change.

| Test, ratio | Main, old read | Main, fixed read | (e), old read | (e), fixed read |
|---|---|---|---|---|
| Red slab shared / alone (bound ±5%) | 0.966 (replay) | 0.867 (replay) | 1.064 (GPU) | 0.959 (GPU) |
| Reflector across the fine grid's face / outside (bound ±25%) | 0.967 (replay) | 1.078 (replay) | 0.869 (GPU) | 0.969 (GPU) |

At the fixed read, the GPU gives the red slab 0.964 / 0.959 / 0.987 at x 0.05 / 0.125 / 0.2
(`runs/part2-fixed-reads-values.txt`). The replay gives 0.964 / 0.958 / 0.950. It agrees at x 0.05 and 0.125, but not
at x 0.2, for a reason not found.

The remaining loss under (e) and main's 13% come from the capture of the slab's thin faces, not from the walls
(`tools/replay/cause.py`, `cause2.py`). The red slab's −z faces send the same red power in both scenes (0.7111 alone,
0.7115 shared). In the alone scene, the 0.25 m grid catches the 2 cm thin faces, one capture sample each (0.0156 m²,
3.4 times the top face's real area), and the 0.5 m grid inherits them. The 0.5 m grid's own capture, in the shared
scene, misses them. The sunlit top face adds light, and the dark side faces stop some.

| Alone scene in the replay | (e): shared / alone | Main: shared / alone |
|---|---|---|
| As captured | 0.9575 | 0.8673 |
| Without the +y top face | 1.1103 | 1.0006 |
| Without the ±x and −y faces | 0.8748 | 0.8673 |
| Without every thin face | 1.0006 | 1.0006 |

The strips of #42 rise for the same reason. #42's rule predicts a ratio of 1.02, and the GPU gives 1.072: a red strip's
thin dark side face covers 1/8 of its 0.5 m cell face in the capture instead of its real 1/25, and it takes that share of
the light that passes, in the scene of the strips alone.

### The cockpit at 1:41 under (e)

The issue's Expected section judges each cabin region on the stored light of its own cell faces: the filtered diffuse
lobe of each cell face that holds the region's surface, on the surface's own side. With the nose as is (A) against #20's
case N1, the nose's front side only (B), A − B must stay at most 0.0002 in luma (Rec. 709 weights), in the 0.5 m and the
1 m grid. A and B are volume dumps of film frame 60 of the 1:41 shot, glow unrestrained, with the walls and rule (e)
built (`tools/cabin-take.sh`, `tools/cockpit-research-patch.py`). `tools/replay/cabin.py` reads the GPU's filtered
lobes from them (`runs/part2-cabin-own-faces.txt`):

| Region | Grid | Cell faces with surface | A − B of their own lobes | B |
|---|---|---|---|---|
| Cabin floor | 0.5 m | 97 | 0.0000 | 0.0009 |
| Cabin floor | 1 m | 26 | 0.0000 | 0.0010 |
| Console | 0.5 m | 17 | 0.0000 | 0.0004 |
| Console | 1 m | 7 | 0.0000 | 0.0001 |
| Left wall | 0.5 m | 96 | 0.0191 | 0.0045 |
| Left wall | 1 m | 43 | 0.0200 | 0.0029 |

The 0.0002 bound rests on this recorded measurement. A test cannot hold it without the shuttle's content, because the
bound is in the shuttle's light units. The closed-box tests of `VolumeWallTests` bound the same leak relative to the
light inside the box: below 1e-3 at every cell size, measured at most 1.8e-4.

The floor's and the console's screen pixels still change (+10.4 and +5.6 levels against N1). That light enters through
the broad specular read of cell faces without surface, from below the floor's plane (`tools/replay/cabin2.py`,
`cabin3.py`). It belongs to #48.

**The left wall's path.** `tools/replay/trace.py` follows the 1 m grid's largest left-wall lobe upstream, cell by cell
(`runs/part2-left-wall-trace.txt`, picture `evidence/left-wall-path.png`):

| Step | Cell (1 m grid) | Cabin place of its center | Outgoing A − B | Plates there | The tap that brings most |
|---|---|---|---|---|---|
| Reader | (4, 7, 5) side 0 | plate at (−2.30, −0.51, −12.49) | lobe 0.364 | the left wall | direction 4, tap (1, −1, 0), pass 1.00 |
| 1 | (5, 6, 5) | (−1.48, −1.48, −12.48) | 1.81 | none | tap (1, 0, −1), pass 1.00 |
| 2 | (6, 6, 4) | (−0.48, −1.48, −13.48) | 4.47 | none | tap (1, 0, 0), pass 1.00 |
| 3 | (7, 6, 4) | (0.52, −1.48, −13.48) | 4.45 | none | tap (1, 0, −1): pass 0.00, shows 3.55 |

- At step 3, the link from cell (8, 6, 3) sends 0.588 of its share from side 4, the starboard nose lamp's back face
  (light A 26.7, B 0.01), and 0.412 from side 1, the hull skin.
- The path runs through open cells at cabin y −1.48, a meter under the cabin floor (y −0.5). Every link on it passes
  1.00. So the light is real light in the space under the floor, and no link is wrong.
- The left wall's 1 m cell spans y −1 to 0, so one plate holds the wall both under and above the floor. Its mean point
  lies at y −0.51, 1 cm under the floor's plane, so its cell face reads the space under the floor. The wall's pixels
  above the floor take that light.
- Only a finer cell, or a plate split at the floor, separates the two. The 0.5 m grid's left wall (0.0191) was not
  traced cell by cell. The 0.5 m grid holds no lamp (it ends at z −13), so its share of this light enters from the 1 m
  grid.

**Plates that send on no link.** In the A dump, 207 of 2885 lit plates send on no stored link: 6.50% of the lit area and
31.03% of the lit power (`tools/replay/unsent.py`, `runs/part2-unsent-plates.txt`).

- 11 plates have no crossing link. They hold 0.16% of the area and none of the power.
- 196 plates cross links whose end point they do not see.
- The store drops no plate whole.
- Two plates carry the power, 15.49% each: side 5 of the 1 m cells (5, 6, 3) and (8, 6, 3), the nose lamps' front
  faces (`glow3`).

The model (`tools/glbcell.py`) puts only opaque, double-sided fuselage and glow patches in cell (5, 6, 3), and no glass.
The lamp is a painted patch of the nose's outer skin, and its front face looks forward, out into space. The end points
of its crossing links lie in front of the lamp's plane but behind the skin's side plate (sides 0 and 1, cover 1),
because flat plates stand in for a curved skin. So the lost light is the lamps' outward light, which no cabin surface
would get. The 0.5 m grid does not reach the nose in this shot, so the dump cannot say whether a finer grid sends it.

**The store.** 367 of the cockpit's stored links have more than three sending plates, up to 6 (`tools/replay/fourth3.py`,
`runs/part2-cockpit-store.txt`). Before the kept plates took the dropped share, those links lost 12.0% of their sent
light on average and 29.6% at most.

## Part 1: test results

Each "off" value comes from the head at the start of the work (`runs/red-start-head.log`) or from a switch-off run
(`runs/walls-0.log`). Each "on" value comes from `runs/walls-1.log`. A range covers the three cell sizes 0.25, 0.5 and
1 m.

| Test (VolumeWallTests) | Off | On | Bound |
|---|---|---|---|
| Closed box, walls inside cells: near face outside / inside | 1.5e-5 | 1.2e-7 | < 1e-3 |
| Closed box, walls on cell borders | 4e-8 | 0 | < 1e-3 |
| Closed box: cell faces that read outside it (new, after the repair) | 0.16 to 0.51 | 1.1e-6, 3.0e-5 in the coarser grid | < 1e-3 |
| Closed box on a floor: the largest pixel outside it (new, after the repair) | 0.035 to 0.335 | 0.021 to 0.476 (#52's read) | < view without the volume + 1e-3 (fails) |
| Surface behind a single-sided sheet | ≤ 7.7e-7 | 0 | < 1e-3 |
| 3a: cell face on a thin floor, floor at 0.3 / 0.7 of the cell | 0.306 / 0.408 | 0 / 0 | < 1e-3 |
| 3b: screen pixel on a thin floor, floor at 0.3 / 0.7 | 0.337 / 0.272 | 0.0458 / 6.5e-6 | < 0.06 |
| Light under a thin floor at a surface 5 cells above | 0.0596 (0.25, 0.5 m), 0.0023 (1 m) | 1.3e-9, 0 | < 1e-3 |
| Wash along a wall / arithmetic | 0.454 to 0.458 | 0.975 (0.25 m), 0.920 | 0.85 to 1.15 |
| Wash along a slanted wall | 0.422 to 0.427 | 0.797 to 0.802 | 0.75 to 1.2 |
| Wash in a corner of two walls in one cell | 0.387 to 0.390 | 0.915 to 0.968 | 0.85 to 1.15 |
| Wash at a wall's end | 0.483 to 0.522 | 0.766 (0.25 m), 1.021 | 0.7 to 1.1 |
| Light behind a wall's end / front | 0.052 to 0.057 | 0.099 to 0.138 | < 0.15 |
| Grid moved by one cell: largest change between frames | about 0.011 | about 0.0013 | < 0.02 |
| Wall moved across a reference point: largest step | 0.0099 | 0.029 (0.25, 1 m), 0.064 (0.5 m) | measured |
| Mirrored emitter: on a border / in the middle of a cell | 1.40 or 1.30 / 1.0 | 0.851 / 1.0 | measured |

Known-answer tests of #49 and before, with the switch on (`runs/known-answer-3-walls1.log`):

| Test | Off | On | Bound |
|---|---|---|---|
| ASmallEmitterAcrossOpenAir… | 1.095 | 0.910 | 0.85 to 1.15 (was 0.95 to 1.15) |
| OppositeFacesOfTheOuterFade…, light of face 1 | 0.2857 | 0.2433 | ± 2% of face 0 (fails on) |
| AnEmitterJustOutsideTheMiddleGrid… | passes | passes after the edge read | unchanged |
| The other 38 tests of the four classes | pass | pass | unchanged |

With the switch off, all 41 pass (`runs/known-answer-3-walls0.log`).

The repair of `linkTo` (below) moves the tests of this table by at most 0.004: the wash along a wall to 0.972 and 0.916,
the corner to 0.912 to 0.966, and the step of a wall across a reference point to 0.030 and 0.065 (`runs/walls-fix1.log`).
The known-answer tests keep their values; only OppositeFaces fails (`runs/known-answer-fix1.log`).

## The closed box leaks onto a floor: cause and repair

The first test of the closed box measures only the middle of the near wall's outer face. The pictures put the same box
(0.5 m cells) above a gray floor. With the first prototype and the switch on, red light from the emitter inside the box
showed on the floor under the box and in front of it. With the light volume off, no red shows.

### Cause

`tests/Tertius.Rendering.Tests/VolumeWallDiagnosis.cs` reads the volume's buffer after one frame and repeats on the CPU
the link of every tap into each cell whose reference point lies outside the box. Its sum matches the GPU's outgoing light
to 2e-4 of the inside's largest (`runs/diagnosis-1.log`).

- No red reached an outside cell through a tap's pass share from a cell inside the box: 0 of the 172.1 summed over the
  outside cells and directions.
- All of it came as shown light. The source was the plate of the far wall's inner face and the emitter (one +z bucket,
  in the cell row whose reference point lies behind the far wall). A path from that row's reference point to an outside
  cell beside the box crosses that plate first and a side wall after it. `linkTo` let the plate show its light to the
  path's end, because the end lies in front of the plate's plane and the path crosses the plate's rectangle. The side
  wall's plates counted only toward the pass share, which they set to 0. They did not hide the light that the plate
  showed.

This is hypothesis H-A of the line orchestrator in a sharper form. The rule "a plate shows its face to the end point of a
path that it stops" is right only when no other plate stops the path between the plate and the end point.

### Repair inside `linkTo`

A plate's shown light now reaches the end point only by the share that every plate that the path crosses after it lets
through (`visibleAfter` in volume.glsl):

```glsl
float seen = share * visibleAfter(level, c, from, at, low, high, reader, hitParameter(plate, from - vec3(q), b));
showing += seen;
shown += seen * outgoingLight(k, bounceNumber);
...
float scale = 1.0 / max(1.0, showing);
```

where

- `share` = the share of the path that this plate stops (`stopped`).
- `hitParameter(...)` = where the path meets this plate's plane, as the share of the path from the upwind reference point
  `from` to the end point `at`, 0 to 1.
- `visibleAfter(...)` = the product of (1 − share) over every other plate in the link's cells that the path crosses at a
  larger parameter, so between this plate and `at`.
- `showing` = the summed visible shares of the plates that show light. `scale` keeps their sum at most 1. It was
  1 / max(1, toward), the count of all plates that face `at`, which the visible shares now replace.

The pass share and the dark share keep their rule. `visibleAfter` loops over the link's plates again for each plate that
shows light, so the plate tests of a link grow by the link's plates for each showing plate.

### Measurements

| Measure | Today (switch off) | Prototype before the repair | After the repair |
|---|---|---|---|
| Red over every outside cell and direction, 0.5 m grid | | 172.1 | 0.000374 |
| AClosedBoxSendsNoLightToACellFaceThatReadsOutsideIt, 0.5 m grid / next coarser (bound 1e-3) | 0.408 / 0.512 | 0.0787 / 3.1e-5 | 1.1e-6 / 3.0e-5 |
| Same, 1 m grid | 0.162 | 0.0787 | 1.1e-6 |
| AClosedBoxLightsNoFloorAndNoOuterFaceAroundIt, floor 1.6 cells under, cell 0.25 / 0.5 m: largest, mean | 0.141, 0.0137 | 0.147, 0.0073 | 0.121, 0.0050 |
| Same, cell 1 m | 0.035, 0.0036 | 0.059, 0.0026 | 0.021, 0.00063 |
| Same, floor 0.5 cells under, cell 0.25 / 0.5 m | 0.335, 0.0133 | 0.479, 0.0078 | 0.476, 0.0076 |

The second test is the volume's side of the picture: the largest red of a filtered lobe that reads at a place outside the
box, as a share of the largest red outgoing light inside the box. A lobe reads at its cell face's plate, so a lobe of
the box's inner face reads inside the box, even when its cell's reference point lies outside.

### What remains in the pixels

After the repair, the pictures' test still fails. Every lobe that reads outside the box is clean (at most 4.5e-6 of the
inside's light in the 0.5 m grid and 8.2e-5 in the 1 m grid, `runs/diagnosis-lobes.log`). The remaining red comes from
the screen receiver. A floor pixel reads 0.45 cells above the floor and blends the lobes of 8 cells. One row of those
cells holds the box's bottom wall, and that row's +y lobe belongs to the bottom wall's inner face, which is lit red. The
same happens in the 1 m grid, where the pixel's share fades to the coarser grid. This is the pixel's read of #52. A lower
eye, whose floor lies wholly in the 0.5 m grid's full share, still gives 0.078 (`runs/diagnosis-eye.log`).

Red excess (red minus green, 8-bit codes, pixels over 20 / sum over 5) of the pictures:

| Picture | Off | On, before the repair | On, after the repair |
|---|---|---|---|
| Near view, floor 0.5 cells under the box | 45,694 / 3.70M | 30,834 / 2.81M | 26,682 / 2.23M |
| Near view, floor 1.6 cells under | 53,063 / 2.72M | 24,280 / 1.68M | 8,507 / 0.43M |
| Far view (only the 0.5 m grid holds the box), floor 1.6 cells under | 62,698 / 3.82M | 26,124 / 1.61M | 21,778 / 1.17M |
| Far view, box and floor raised 0.4 cells | 64,637 / 4.04M | 16,296 / 1.07M | 7,187 / 0.36M |
| Far view, light volume off | 0 / 0 | | |

## Open questions of the design

1. **The rectangle rule at a box's edges and corners.** The closed boxes of the tests pass at 1e-7 or 0 on the near face.
   The floor pictures leaked at the box's edges, but the cause was the order of plates along a path, not the rectangle
   rule (see "The closed box leaks onto a floor"). At a wall's end
   the wash is 0.766 of the arithmetic at 0.25 m and 1.021 at 0.5 and 1 m. The light behind the end is 0.099 to 0.138
   of the front. It is the blur of the sharp edge at the emitter's plane, and it grows with the restored wash.
2. **How far the known-answer tests move.** The small emitter goes from 1.095 to 0.910. The opposite faces of the outer
   fade go from equal to 15% apart (today the mirrored emitter is 30% to 40% apart on a border). See "The mirror
   asymmetry".
3. **The band on a wall's thin side.** The share of the lit side's light on the dark side of a wall inside a cell, by
   distance from the wall:

   | Distance (cells) | 0.25 m | 0.5 m and 1 m |
   |---|---|---|
   | 1.125 to 1.25 | 0.901 | 0.881 |
   | 1.0 to 1.125 | 0.748 | 0.731 |
   | 0.875 to 1.0 | 0.570 | 0.557 |
   | 0.75 to 0.875 | 0.391 | 0.382 |
   | 0.625 to 0.75 | 0.238 | 0.233 |
   | 0.5 to 0.625 | 0.085 | 0.083 |
   | 0 to 0.5 | 0 | 0 |

   The band is about 0.75 cells wide: 0.19 m, 0.375 m and 0.75 m. It comes from the screen receiver, which blends 8
   cells at the pixel's point plus 0.45 cells along the normal. That is issue #52. With the switch off, the same run
   gives 0.79 down to 0.08 over the same 0.75 cells.
4. **Plate tests per frame.** The counters `TERTIUS_DEBUG_VOLUME_COUNTS` gave:

   | Scene | Source pass | Filter |
   |---|---|---|
   | Deck | 1,654,024 | 536,289 |
   | Cockpit at 1:41 | 5,389,552 (7,805,190 after the repair) | 4,584,164 (6,601,650 after the repair) |

## Cost of the reads

- The source pass reads about 93 buckets per cell and direction on average: 108 for tilted directions, 48 for the
  diagonal. Today it reads 6. That is about 83.5M bucket reads per frame against 5.4M.
- A form that computes the links once per cell for the 26 neighbors reads 124 bounding-box cells × 6 = 744 buckets per
  cell, about 10.4M per frame.
- The edge read touches 721 cells per direction: 721 × 32 directions × 2 levels × 2 bounces = 92,288 cell-directions per
  frame.
- A receiver that weights each of a pixel's 8 cells by a link from the pixel to the cell's reference point would read
  about 48 plates (96 vec4 reads) and make up to 384 plate tests per pixel and grid. Today a pixel makes 24 reads. It is
  not built.

## A wall that passes a reference point

- **The camera moves the grid.** The grids follow the camera in whole cells of their own size. `LightVolumePass` sets
  `float Origin(double x) => (float)Math.IEEERemainder(x, width) - side / 2 * width;`, so the world corner is
  w·round(cam/w) − 8w and every reference point stays fixed in the world. A move of the grid by one cell changes the wash
  by about 0.0013 at most, against about 0.011 of pixel noise today.
- **A wall moves through a still grid.** The wash steps by 0.029 at 0.25 m and 1 m, and by 0.064 at 0.5 m. The larger
  step at 0.5 m sits at x = 1.62 to 1.64 cells, probably from the quantization of the capture. It is measured, not
  repaired.

## The mirror asymmetry

The reference point is off center (17/32). A surface on a cell border is 0.53 cells from one reference point and 0.47
cells from the other, so a scene and its mirror image read different cells. The research flag 4 (the
`TERTIUS_VOLUME_CENTERED_REFERENCE` environment variable) puts the reference point at the center, with the tie rule that
a point on a plate's plane counts as in front. It makes both mirror cases equal (ratio 1.0), but a one-cell emitter on a
whole coordinate then gives 2.73 times the arithmetic. So the prototype keeps 17/32 (`runs/centered-*.log`).

## The cockpit at 1:41

The films are means of 120 frames at the fixed exposure of the #20 study (6.0043726). All of them use the unfixed shuttle
of this worktree's content folder (model.glb SHA-256 796463e0bfdf). "today" is the switch off with the glow restrained.
"off" and "on" send the glow in full (`TERTIUS_VOLUME_GLOW_IN_FULL=1`). "on, before the repair" is the first
prototype; "on" has the repair of `linkTo`. The numbers are mean RGB differences in 8-bit codes, from
`tools/cockpit_regions.py`.

| Film | Dark canopy | Overhead panel | Left wall | Cabin floor | Console |
|---|---|---|---|---|---|
| off − today | +21.0, +20.2, +14.3 | +42.4, +41.1, +31.4 | +12.9, +12.9, +10.5 | +29.9, +31.4, +30.9 | +13.2, +11.7, +9.2 |
| on, before the repair − today | +13.0, +12.5, +9.1 | +62.8, +61.6, +49.6 | +9.0, +9.1, +7.4 | +6.7, +6.9, +6.2 | +5.1, +4.7, +3.7 |
| on − today | +1.9, +1.8, +1.1 | +3.6, +3.0, +1.6 | +9.8, +9.9, +8.1 | +9.3, +9.7, +8.8 | +6.7, +6.2, +5.1 |
| on − off | −19.2, −18.5, −13.2 | −38.8, −38.1, −29.8 | −3.1, −3.0, −2.4 | −20.6, −21.7, −22.1 | −6.5, −5.5, −4.2 |

- The overhead panel's +20 codes over the switch off came from the leak: with the repair, the panel lies 3.6 codes over
  today and 38.8 under the switch off.
- The cabin floor lies 9.3 codes over today (the bound is 3.5). This film sends the glow in full and "today" restrains
  it, so the difference holds both the walls and the glow. A film with the switch on and the glow restrained would
  separate the two. It is not taken.
- Plate tests per frame in this film: source 7,805,190 and filter 6,601,650 (before the repair 5,389,552 and
  4,584,164).

## The reference point at 33/64

The research flag 8 (`TERTIUS_VOLUME_REFERENCE_33_64=1`) puts the reference point at 33/64 of the cell. The runs
`runs/walls-fix1.log` and `runs/known-answer-fix1.log` (17/32) and `runs/ref33-walls.log` and `runs/ref33-known.log`
(33/64) have the switch on and the repair in.

| Measure | 17/32 | 33/64 |
|---|---|---|
| OppositeFacesOfTheOuterFade (bound 2%) | fails: 0.2433 against 0.2857 | passes |
| Mirrored emitter on a border / in a cell's middle | 0.851 / 1.0 | 0.851 / 1.0 |
| Wash at a wall's end, 0.25 m / 0.5 and 1 m | 0.766 / 1.021 | 0.766 / 1.021 |
| Light behind a wall's end | 0.099 to 0.138 | 0.099 to 0.138 |
| One-cell emitter across open air (ASmallEmitterAcrossOpenAir, 0.85 to 1.15) | passes (0.910) | passes |
| Wash along a wall, 0.25 m / 0.5 and 1 m | 0.972 / 0.916 | 0.972 / 0.916 |
| Wall moved across a reference point: largest step, 0.25 / 0.5 / 1 m | 0.030 / 0.065 / 0.030 | 0.046 / 0.065 / 0.046 |
| The other 40 known-answer tests | pass | pass |

The mirrored emitter of VolumeWallTests does not move at all between the two offsets. So its 15% does not come from the
offset's size. The emitter lies exactly on a cell border, and the plate of a surface on a border goes into the cell on one
side of it. That choice does not depend on the reference point.

## Design changes against the wiki page

- **Edge read through coarse links.** A fine grid reads the coarse grid's light at the point where the path from the
  outside tap's reference point to the inside cell's reference point enters the fine grid, through the coarse cell's
  links. Without it, a fine reference point inside an emitter slab read nothing (AnEmitterJustOutsideTheMiddleGrid gave
  0).
- **Tie rule.** A point on a plate's plane counts as in front, so a link between two points on one plane does not cross.
- **`plateOf` takes a bucket index**, so the source pass and the filter read plates the same way.
- **The bounce number goes into the sweep's push constant** (`level | bounce << 8`), because the parent read needs it.
- **Moment units**: area times position in the cell, in 1/256 of the cell's width.
- **The sweep stencil is computed once per work group**, not once per slice.
- **Debug counters**: the source pass adds its plate tests to `stats.y` and the filter to `stats.z`.
  `TERTIUS_DEBUG_VOLUME_COUNTS` names a file for them.
- **A test hook** `VulkanRenderer.ReadVolumeFiltered()` reads the filtered field.
- **Order along the path in `linkTo`**: a plate's shown light reaches the end point only by the share that the plates
  after it on the path let through (`visibleAfter`). See "The closed box leaks onto a floor".
- **Research flag 8**: the reference point at 33/64 (`TERTIUS_VOLUME_REFERENCE_33_64=1`).
- **Test hooks for the diagnosis**: `VulkanRenderer.ReadVolumeWords()` and the offsets `LightVolumePass.SurfacesOffset`,
  `FieldOffset` and `BounceOffset`.
- **The research flag "glow in full"** (`TERTIUS_VOLUME_GLOW_IN_FULL=1`) sends emission unrestrained, for the cockpit
  pair.

## Files

- `evidence/`: the picture pairs as JPEG sheets, off on the left and on on the right. The far-novolume sheet has the
  light volume off on the left.
- `runs/`: the logs of each GPU take.
- `tools/replay/`: the CPU replay of part 2 (`replay.py`) and its scripts, run on buffer dumps (`*-words.bin` and
  `*-meta.txt`) in the current folder. The dumps are in `captures/issue47/dump*/` of the worktree, which git ignores.
  Part 1's replay, `VolumeWallDiagnosis.cs`, is removed.
- `tools/takes.sh`: the takes (tests, pictures, cockpit, deck). `tools/cockpit_regions.py`: the region means.
  `tools/cockpit.json` and `tools/deck-counts.json`: the demo scripts.
- `tools/cabin-take.sh` and `tools/cockpit-research-patch.py`: the A and B dumps of the 1:41 frame. The patch is a
  research switch that is applied for the take and then reverted. `tools/glbcell.py`: the model's triangles in one cell.
  `tools/left_wall_path.py`: draws `evidence/left-wall-path.png` from the trace.
- The full PNGs are in `captures/issue47/` of the worktree, which git ignores.
- Part 3: `tools/take.sh` (one take of a built export under the GPU lock, with its take.txt), `tools/gain/` (the
  scouting script of the 12 shots, the doorway script and the pair runner), `tools/gain_regions.py` (the gain pairs'
  regions and pictures), `tools/link-price/` (the link pass's timing experiments as diffs against 7fdbf7b57, and their
  runners), and the replay scripts `regions3.py`, `regions3_probe.py`, `deck_floor_split.py` and `deck_floor_senders.py`.
  Their dumps are `captures/issue47/cockpit/dump-head/f60` and `captures/issue47/gain/deck-dump/f60`.
