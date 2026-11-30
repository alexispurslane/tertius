# The share and the hand-overs between the light volume's grids (issue #75)

This is the research record of #75: the light volume's three grids hand their light over by one function of the camera's place, the share, so that a snap of a grid moves no light. ARCHITECTURE.md, "Directional light volume", "The share and the hand-overs between the grids", states the rule as it is built. This record keeps the measurements that chose it.

Terms:

- A snap: a grid moves by one cell, when the camera crosses the middle between two points of the grid's lattice.
- H: half the cells per axis that a grid stores (8 for the 0.25 m and 0.5 m grids, 9 for the 1 m grid).
- A user's read span: how many cells a user of a grid reads beyond the place that it asks for, toward the grid's faces.
- The share: `clamp(H - readSpan - d, 0, 1)`, where d is the place's largest distance from the camera along the camera frame's axes, in cells. A pixel reads with span 1.5 (`readShare`). The sweep, the capture's hand-over and the restriction read one cell with span 0 (`cellShare`).
- The trees, each an export with its own git in `captures/issue73/stop75/` of the lead's worktree, with the research hooks:

| Name | Branch and commit | Cells per axis | The rule |
|---|---|---|---|
| main | main 4ed3fea43 (`../main-4ed`) | 16, 16, 18 | Before #75: the sweep takes the coarser grid's light only for places outside the grid, and a pixel's share falls over the last cell of each grid's reach. |
| h16 | issue-75-grid-share 04c6f0628 | 16, 16, 18 | #75's first design: one share of the camera, read span 1.5 for every user. |
| e18 | research/issue-75-e18 1a576edbe | 16, 16, 18 | The span variant: each user's own read span. It is the rule that #75 builds. |
| e18r | research/issue-75-e18r 802c2fe57 | 16, 16, 18 | e18 with the sweep's cost repair, not kept. |
| s18 | research/issue-75-s18 242e82bcb | 18, 18, 18 | The span variant. |
| e20 | research/issue-75-e20 7aa51fac9 | 16, 16, 20 | The span variant. |
| f18, o20, b20, o22, b22 | research/issue-75-f18 and others | 18/18/18, 16/16/20, 18/18/20, 16/16/22, 18/18/22 | The first design at other sizes. |

## The decision

The project orchestrator chose e18: 16, 16 and 18 cells, the buffer of main (19,297,088 bytes), and each user's read span. s18 (18, 18, 18) was nearer main in the stills and kept the opaque sheet closed, and it cost +0.349 ms on Linux and 4.8 MB more. 18, 18, 18 was refused.

## The stills

![The four still scenes: main 4ed3fea43, span 16/16/18, span 18/18/18 and span 16/16/20](pictures/stills-span.jpg)

Columns, left to right: main 4ed3fea43 (`captures/issue73/main-4ed`), e18 1a576edbe (`stop75/e18`), s18 242e82bcb (`stop75/s18`) and e20 7aa51fac9 (`stop75/e20`). Rows: the corridor, the cockpit, the deck (`demo-exit`, tick 399) and the orbit hallway. Each tree is its own Release build, with the fixed shuttle (model sha256 `5fa69fb0be66`), frozen and settled (frame 59 of each still script in `tools/`). Each scene holds main's exposure, in stops: corridor 3.062, cockpit 2.954, deck -0.041 and hallway 4.292 (`tools/exposures.txt`). e18r's corridor and deck stills are byte-identical to e18's.

Each tree against main, in levels of 255 of the Rec. 709 luminance of the 8-bit sRGB captures: the signed mean of the frame, the mean of its absolute difference, and the region of a 3 × 3 grid with the largest absolute signed mean (`data/stilltable75.md`, by `tools/stilltable75.py`):

| Scene | h16 (first design) | e18 (built) | s18 | e20 |
|---|---|---|---|---|
| corridor | +8.22 / 8.36 / bottom right +15.4 | +1.75 / 2.02 / top left +4.4 | +0.32 / 1.96 / top left +4.8 | +9.00 / 9.31 / top right +20.9 |
| cockpit | +0.83 / 1.93 | +0.93 / 1.53 / bottom left +3.2 | -0.42 / 0.72 / top left -0.9 | +1.17 / 1.68 |
| deck | +4.98 / 5.84 / middle right +12.8 | +1.66 / 1.81 / bottom left +3.7 | +0.90 / 1.14 / middle right +2.1 | -2.56 / 3.61 |
| hallway | +0.29 / 0.31 | +0.02 / 0.04 | +0.01 / 0.04 | -17.32 / 17.32 |

![The corridor still, e18 against main, red where e18 is brighter](pictures/diff-corridor-span.jpg)

![The deck still, e18 against main, red where e18 is brighter](pictures/diff-deck-span.jpg)

The difference pictures show e18 against main, red where e18 is brighter, blue where it is darker, from the stills above. On the deck the added light is a band across the floor and the hull walls at one distance from the camera, with a sharp near edge and a soft far edge: the shape of a pixel's hand-over from a finer grid to the coarser one. In the corridor it is two bands of distance on the walls. The stills hold no depth, so the bands' distances (1.375 to 1.625 m and 2.75 to 3.25 m by the rule) are not confirmed in meters. Which wrong light the coarser grid gives there is #78's question.

e20 adds an orange wash in the corridor that no other tree shows. With the spans, the 1 m grid's last cells (9 to 10 m with 20 cells) carry their own light at a part of the share. A hypothesis, not tested: sunlit surfaces outside the hull share those cells with the hull wall, and their light passes the wall (#68). The same tree closes main's hallway leak (-17 levels), which no issue held then.

## Closure

A closed cube of black walls at a distance from the camera, a sky of 10 outside, and a white receiver 2 m ahead (`ResearchSkyClosure75`). The light that reaches the receiver, closed against open:

| Walls at | main | e18 | s18 | e20 |
|---|---|---|---|---|
| 7.5 m | 0.0002 | 0.0003 | 0.0002 | 0.0003 |
| 7.9 m | 0 | 0 | 0 | 0 |
| 8.2 m | 0.069 | 0.55 | 0.55 | 0.10 |
| 8.5 m | 0.0001 | 0.50 | 0.50 | 0.0001 |

With 18 cells in the outer grid no closed room opens nearer than 7.9 m. A wall in the cell from 8 to 9 m passes the sky by 1 − share, up to half. #25's three tests now lock that (ARCHITECTURE.md). On their old scenes:

| Test | main | e18 | s18 | e20 |
|---|---|---|---|---|
| Shell walls, closed / open | 8.9e-5 | 0.50 | 0.50 | 1.0e-4 |
| Sunlit reflector at 8.5 m / at 7.5 m | 2.781 / 2.822 | 1.37 / 2.807 | 1.38 / 2.816 | 2.741 / 2.807 |
| Opaque sheet, blocked / open | 0.098 | 0.461 | 0.098 | 0.461 |

With 16-cell fine grids, the sheet's receiver at 3 m lies in the 0.5 m grid's read ramp, and the 1 m grid's coarse cells let the light past the sheet's edges. That leak belongs to #77. The test holds the sheet below half of the open light and names #77.

## The pinned scenes of LightVolumeWallSceneTests

The first design (h16) moved the hand-overs of the capture and the transport into the fine grids' scenes. The built rule moves them back to the grids' outermost cells, so the pins return to about their values before #75. The tests keep the built rule's values and main's. The first design's values, per cell size of 0.25, 0.5 and 1 m:

| Test | h16 | Built rule |
|---|---|---|
| Closed box on a floor, gap 0.5 cells | 0.3097, 0.3097, 0.2952 | 0.2952, 0.2966, 0.2966 |
| Closed box on a floor, gap 1.6 cells | 0.1731, 0.1731, 0.07993 | 0.09205, 0.09226, 0.07990 |
| Closed box, walls inside cells | 1.282e-5, 1.282e-5, 1.435e-5 | 1.459e-5, 1.459e-5, 1.435e-5 |
| Wash along a slanted wall | 0.4283, 0.4268, 0.4270 | 0.4283, 0.4289, 0.4291 |
| Wash at a wall's end | 0.5208, 0.5389, 0.5389 | 0.5208, 0.5509, 0.5540 |

## Continuity at a snap

The camera walks along −z in ten settled steps of 2 cm across the place where one grid snaps, and the light of a receiver at each step forms a row `lights[0..9]`. The test holds the second difference at the snap to the largest second difference at the other steps:

```csharp
private static float StepAt(float[] lights, int i) =>
    MathF.Abs(ChangeAt(lights, i) - (ChangeAt(lights, i - 1) + ChangeAt(lights, i + 1)) / 2);
private static float ChangeAt(float[] lights, int i) => lights[i + 1] - lights[i];
```

where

- `ChangeAt(lights, i)` = the change of the light from step i to step i + 1.
- `StepAt(lights, i)` = how far the change at i lies from the mean of the changes beside it.

The step at the snap (i = 4) must not exceed the largest `StepAt` at i from 1 to 7 except 4, plus 0.2% of the light. A kink shows equally at two neighboring changes, so it passes. A step shows in full at the snap and at half size beside it, so it fails once it is more than about twice the slack. Main's step of 25% fails by far. The rows (`AnEndWallLitAlongACorridorChangesNoMoreAtASnapThanBetweenTheStepsBesideIt`): each grid's corridor, a gray baffle wall in the last cells of the 0.25 m grid (1.72 m) and of the 0.5 m grid (3.45 m) with the emitter behind it, and an emitter at 8 m in the 1 m grid. `TheSkyThroughWallsInTheOuterGridsLastCellChangesNoMoreAtASnapThanBetweenTheStepsBesideIt` adds walls at 8.4 m with the sky behind them. Every row passes on the built rule. The research form of the test (`ResearchSnapContinuity75` in the exports) held the change at the snap to the spread of the other changes. It passed every row on e18, s18 and e20 except one on e18: the 0.25 m grid with the baffle and the end wall 1.6 m ahead, 0.000233 against a bound of 0.000230. There the kink came one step before the snap, where the end wall entered the read ramp, and the second-difference form passes it.

The yes-or-no decisions do not flip at a snap. The wall test (`WallAcross`, `volume_source.comp`) runs after the restriction and sees a cell's full cover. `reflectsDirectLight` goes false only where the coarse face's capture weight 1 − share reaches 0, and there the face's part is 0 too.

## The place of a grid: the snap-move instrument

`TERTIUS_DEBUG_VOLUME_SNAP` moves the camera's place at which one grid snaps by a fraction δ of a cell, so frames up to δ past a snap keep the old placement. Two placements are both legal there. A walk with the switch against the walk without it gives each frame's difference: the mean absolute difference of the region with the largest one, in levels of 255.

- The differences peak exactly at the frames inside the window, and one frame gives the same difference for δ = 0.025, 0.05 and 0.1. Frame 66: 0.143 at all three. Frame 117: 0.394 at 0.05 and at 0.1.
- That is the missing tail of the share's ramp: a camera x cells past the snap misses one cell whose share is x, whatever δ is.
- The fit over the 54 frames inside a window, against x, the camera's distance past the 0.5 m grid's snap in cells: 2.9 levels per cell of x, offset 0.025 levels (r 0.43). The history floor at frames outside every window is 0.015 levels. So the line passes through about 0: the tail and the screen history's carry-over.
- Three frames stand about 0.1 level above the line, all near the snap: frame 102 (x 0.002) gives 0.14, frame 66 (x 0.017) gives 0.14 and frame 127 (x 0.018) gives 0.11, against at most 0.08 from the line. One frame gives the same value at every δ. These three are not explained.
- Main's whole-cell move of the 0.5 m grid changes the largest region by 5.65 levels.

`data/fit.txt` holds the table and the fit, by `tools/offset75.py`.

## The steps in the corridor walk (the patch table)

**Correction (2026-11-30): this table does not stand.** Its counts are a control difference: the walk less the same walk with the light volume off. That difference holds the volume's own light and the negative of every light that the volume scales. The volume scales the eye's environment map by its transmission, about 0.045 on the corridor's walls, so the counts hold the settled map's own steps at about 95%, negated (#90, #94). The table also came from another tool than the sentence below names: `captures/issue73/snapstats75.py` over the `patches.json` of `patches73.py walk ... --control`, not `tools/snapframes75.py`. The table stays below as it was recorded.

The corridor walk of #73 (the camera's walk to the cockpit, 180 frames), the volume's part of the frame-to-frame steps: steps per frame, from `tools/snapframes75.py` (`data/snapstats-e18.md`, `data/snapstats-h16.md`).

| Frames | main | h16 | e18 |
|---|---|---|---|
| 0.5 m snaps (17) | 2.00 | 1.41 | 1.41 |
| any snap (56) | 1.38 | 1.14 | 1.12 |
| no snap (123) | 1.08 | 0.91 | 1.02 |
| at 0.04 to 0.05 m per frame: any snap / no snap | 1.40 / 1.30 | 1.17 / 1.13 | 1.17 / 1.25 |

At walking speed the snap frames no longer stand out, and they are no worse than main's. The steps that stay at the 0.5 m grid's z snaps (frames 87, 97, 127 and 137, on the walls) do not depend on the grid's place: a whole-cell move changes no region there by more than 0.11 levels.

**Correction (2026-11-30):** the steps at frames 87, 97, 127 and 137 are in the control walk and not in the picture (#90, closed as not planned). The 0.11 levels stand: they compare the walk with a grid moved by one whole cell against the walk, picture with picture.

## The cost on Linux

Both jobs ran on the Linux workbench's RTX 2000 Ada (driver 595.112.07): the timing deck (`demo-exit`, 120 frames at 1920 × 1080 after 399 ticks) with the fixed shuttle, 6 rounds, each tree built from its own commit, compared in pairs of runs of the same speed mode (#82). Times are medians in ms.

Job 00182e29 (`linux/job-00182e29`, 507 s, $0.092):

| Tree | Cells | Buffer (bytes) | Volume pass | Against main, same-mode pairs |
|---|---|---|---|---|
| main 4ed3fea43 | 14,024 | 19,297,088 | 2.190 | |
| e18 | 14,024 | 19,297,088 | 2.342 | +0.171 (2 pairs) |
| s18 | 17,496 | 24,074,560 | 2.537 | +0.349 (5 pairs, 0.347 to 0.352) |

By step, against main (main's own time first):

| Step | main | e18 | s18 |
|---|---|---|---|
| capture | 0.897 | -0.019 | +0.005 |
| shading of the faces | 0.139 | +0.002 | +0.014 |
| outgoing light | 0.012 | +0.001 | +0.003 |
| restriction | 0.012 | +0.002 | +0.004 |
| source, bounce 1 / 2 | 0.199 / 0.204 | +0.002 / +0.002 | +0.051 / +0.051 |
| sweep of the 1 m grid, per bounce | 0.078 | +0.013 | +0.011 |
| sweep of the 0.5 m grid, per bounce | 0.091 | +0.033 | +0.041 |
| sweep of the 0.25 m grid, per bounce | 0.092 | +0.029 | +0.039 |
| filter, bounce 1 / 2 | 0.101 / 0.106 | +0.003 / +0.009 | +0.013 / +0.022 |

The sweeps hold +0.150 ms of e18's +0.171. The old design (h16) took the coarser grid's light in about 58% of a fine grid's cells and cost +0.178. e18 takes it only in the outermost layer, about 33%, and costs nearly the same. So the cost does not follow the number of cells that take the hand-over. The reading, not measured: the sweep walks a grid slice by slice with a barrier between slices, and every slice has outermost cells, so every slice waits on one more dependent read of the light buffer.

The cost repair (e18r) has two parts. The sweep decides by the cell's integer place whether the cell is in the outermost layer, before any arithmetic of the share. And it issues the read of the coarser grid's light at the start of that cell's work, before its four taps. On the Mac it gained nothing (take 12, volume pass medians: main 3.791, e18 4.012 and e18r 4.023 ms; sweeps 1.133 against 1.140 ms). The pictures are byte-identical to e18's.

Job d42cbc90 (`linux/job-d42cbc90`, 399 s, $0.075), main 4ed3fea43 against e18r:

| Tree | Volume pass, fast mode (5 rounds) | Against main, same-mode pairs |
|---|---|---|
| main 4ed3fea43 | 2.192 | |
| e18r | 2.366 | +0.174 (4 pairs: 0.169 to 0.175) |

By step, e18r against main: the sweeps of the 1 m, 0.5 m and 0.25 m grids +0.014, +0.033 and +0.029 per bounce, the same as e18's. The repair moved nothing, so #75 keeps e18's sweep, where the share alone decides the hand-over. The project accepted +0.171 ms for continuous hand-overs. Issue #92 holds the cost of the hand-over in the sweeps.

## After the merge of main 22fc1729c

The pull request's stills were taken again after the merge of main 22fc1729c (#86's environment map for attached entities), because the shuttle's walls look different on the new base. Main 22fc1729c is on the left, from its own export (`captures/issue73/main-22f`), and the branch at c4cd36768 (`captures/issue73/stop75/head75`) is on the right. Each tree has its own Release build, and both use the fixed shuttle. Each still is frozen and settled, at main's settled exposure: corridor 2.969, cockpit 2.710, deck −0.073 and hallway 4.292 stops (`tools/take13.sh`, `tools/sheet13.py`).

![Settled stills after the merge, main 22fc1729c left, the branch right](pictures/stills-main22f-left-head-right.jpg)

| Scene | Frame, signed | Frame, absolute | Region with the largest signed mean |
|---|---|---|---|
| corridor | +1.89 | 2.14 | top left +4.34 |
| cockpit | +1.22 | 1.82 | bottom left +3.95 |
| deck | +1.62 | 1.76 | bottom left +3.65 |
| hallway | +0.02 | 0.04 | bottom left +0.06 |

The same take made the corridor walk of both trees for the user's video, main left and the branch right, at the walk's held exposure of 2.2587 stops.

## Hardening

Coverage of the changed C# lines against main 22fc1729c, from 137 tests in Debug (the light-volume classes, `DebugVolumeSnapTests` and `OutputDitherTests`): 61 of 61 lines and 18 of 18 branches. The shaders have no line coverage, and the mutants cover them.

The listed mutants (`data/mutants75.json`, `tools/mutate.py`): 22, of which 19 are killed. Three answers:

- C02, the capture's stop half a cell nearer (H − 2 cells): equivalent. The coarser grid then draws meshes whose every fragment lies in a finer cell of share 1, and `volume_surface.frag` returns before any write where the kept weight is 0.
- C01, the capture's stop half a cell farther out (H − 1 cells): judgment call. A lost coarser capture needs a mesh whose bounding sphere lies within H − 1 cells and fragments in a cell whose share is below 1. That is a slab of at most a quarter cell at a share of at least 0.5, at most 6% of one cell's material, from a mesh of one or two raster samples. A test would pin the raster's sampling more than the bound. `FullCellShareReach` names the bound and the reason it follows `cellShare`.
- S11, a pixel's transmission read with span 0: judgment call. It changes only the screen tracer's misses. The read shares `readShare` with the light read, which `TheOuterFadeEndsSevenAndAHalfCellsFromTheCameraWhereverTheGridSnaps` pins (S10 and S02 are killed). A test of its own needs a screen-traced mirror whose ray leaves the screen inside the outer grid's fade.

C03, C05 and C06 survived the first run. `AMovedSnapLeavesAPlacementAwayFromTheSnapAsItWas`, `EachGridTakesTheMoveOfItsOwnValue` and `AValueForEachOfTheThreeGridsMovesEachGridsSnap` now kill them.

## Tools

- `tools/take7.sh`, `tools/take11.sh`, `tools/take12.sh`: the Mac takes (tests, stills, walks, the snap moves and the Mac A/B), inside the dev shell and under the GPU lock.
- `tools/stilltable75.py`, `tools/stillcmp75.py`: the still table and the difference pictures.
- `tools/snapframes75.py`, `tools/offset75.py`: the patch table and the snap-move fit.
- `tools/mac-check75.sh`, `tools/submit75.sh`: the Linux job's check on the Mac and its send (`tools/runpod/gpu_job.py`). The wrapper `ab73b.sh` and the per-step table `modes73t.py` live on research/issue-73-dump, `tools/research73/`.
- `tools/scrubjob75.py`: copies a job's folder here with its transfer code removed.
