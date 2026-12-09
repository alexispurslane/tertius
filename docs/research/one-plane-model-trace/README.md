# The trace's remedies for the doorway bands (#169), parked

## Result

The trace (#169) casts one ray per cell and field direction against the planes, in place of the face visibility, the taps and the sweeps. One ray per direction lights a receiver behind a doorway in hard bands: the light comes through where a ray passes the doorway, and the receiver stays dark between those rays. Two remedies were measured against the bar of #169:

- Remedy A: k rays per direction, spread over the direction's cone in a fixed pattern that follows the lattice, with k = 2 and k = 4.
- Remedy B: one cone per direction. The cone's axis walks the grid whose cell width is nearest the cone's radius, and each plane gives the share of the footprint that its mask covers, front to back.

No remedy meets the bar. A with k = 4 is the only variant that looks like main at the doorway, and its volume costs 0.58 ms more than main's on the deck. The trace is parked, and the sweeps stay the light volume's transport. The trace can come back with a cache of hits for surfaces at rest, which can make 4 rays per direction affordable.

## The bar

1. Across the 16 lattice offsets, the doorway's receiver varies no more than main's, with no hard band.
2. The corridor's step at the snap is no larger than main's.
3. No closed box leaks through the trace above main's bound.
4. The volume's GPU time is at most main's on the deck, the cabin and the crowd.

## The remedies against the bar

The doorway spread is the L1 receiver's light over the 16 lattice offsets, as a share of the open scene's light (`ADoorwayPassesLightAcrossAllLatticeOffsetsInFineAndMiddleGrids`). The volume time is the sum of the light volume's GPU passes, the median of 5 interleaved runs on aleph (RX 9060 XT, RADV) at the render scale 2/3.

| Variant | Doorway spread in L1 (max / min) | Hard band | Corridor | Trace box leaks | Volume time, deck / cabin / crowd |
|---|---|---|---|---|---|
| main (`bd6eabef3`) | 0.92 % to 2.68 % (2.9) | no | largest step 1.8e-4 | 0 | 0.939 / 1.064 / 1.184 ms |
| 1 ray | 0.39 % to 2.79 % (7.2) | yes | largest step 4.4e-5; 2 rows get no light | 0 | 0.616 / 0.842 / 0.880 ms |
| A, k = 2 | 0.82 % to 1.47 % (1.8) | yes, a dark cross | 4 rows get no light | 0 | 0.905 / 1.260 / 1.183 ms |
| A, k = 4 | 2.09 % to 3.73 % (1.8) | no | 1 row gets no light | 1 of 137,416 hits takes a light place inside the box | 1.517 ms on the deck |
| B, cone | 0.01 % to 1.99 % (150) | yes | 2 rows get no light, 1 row 3e-4 | 11 rays at 1 m | 0.819 / 1.340 / 1.150 ms |

In L0, every variant stays near main: main 11.0 % to 19.2 %, 1 ray 14.8 % to 22.0 %, k = 2 11.5 % to 18.1 %, k = 4 13.7 % to 18.1 %, B 10.2 % to 14.2 %.

A row of the corridor test that gets no light holds a small far emitter that lies between the rays. Its snap step then says nothing. Every row that gets light steps at the snap by less than main's largest step.

![The L1 doorway's receiver](pics/doorway-rows.png)

Rows from the top: main, 1 ray, A with k = 2, A with k = 4, B. The first column is the open scene, and the next five are the 1st, 5th, 9th, 13th and 16th of the 16 doorway scenes. Red is the square root of the receiver's light over 0.5, so dark means almost no light.

Main's doorway spread was quoted as 1.6 % to 3.7 % in earlier notes. The test measured 0.92 % to 2.68 % on `bd6eabef3` (`tables/doorway-main.txt`).

## How B handles the range past 2.7 m

The cone's footprint has a radius of 0.372 times its distance. Past about 2.7 m it is wider than the coarsest cell, 1 m. There the footprint square fills the crossed cell, so the cone acts as a beam one coarse cell wide, and it takes each plane by its mask's share of the whole cell. The beam misses a far surface beside its line. It also gives a surface that it meets more light than the wider cone would.

B's partial covers first leaked the red of closed boxes: the footprint of a cone that passes beside a box reaches the masks of the box's inner faces. A light-place check on every lit crossing stopped most of that leak, but 11 rays at 1 m still leak.

## What stays on the #169 branch

- The own-level walk. A ray walks its own grid's planes inside its own grid's box, and each coarser grid's planes past it. Over the cells that dropped bins, it walks the finest planes that hold each point, by #163's rule for the taps. Before, each point of a ray met the finest planes that held it. A baffle then passed from the 0.25 m grid's planes to the 0.5 m grid's at the fine grid's snap, and an end wall lit along a corridor stepped by 2.4e-3 of its red. Main stepped by at most 1.8e-4.
- The dropped-cell rule. A coarse cell that dropped bins, and that the next finer grid's box holds, tests none of its own planes, and the ray walks the finer planes there. Without the rule, a ray of the 0.5 m grid hit the floor beside a closed box in such a cell. That cell's +y face takes the light of every +y surface in it, so the floor gave 0.339 of the box's inner red outside the box (`NoRayFromOutsideAClosedBoxTakesTheRedOfItsInside`).
- `TraceRays` (volume_layout.glsl and LightVolumePass) sets the rays per direction, and the fetch averages them. The branch keeps 1.

B's code is on the branch `research-169-cone`, with the doorway test's picture dump (`DIAG_PNG`).

## Tests that still need pins

When the trace comes back, these tests need pins or new scenes for the trace's rays:

- `LightVolumeWallSceneTests`: the pinned washes (the trace gives about 0.96 of the arithmetic, main about 0.65), and `AClosedBoxWhoseWallsPassThroughTheCoarserGridsCellCentersSendsNoMoreRedOntoTheFloor`, a leak of the pixel read that #167 fixes.
- `AnEndWallLitAlongACorridorChangesNoMoreAtASnapThanBetweenTheStepsBesideIt`, the rows whose small far emitter lies between the rays.
- `ASourceOutsideTheFineGridStillLightsTheReceiverThroughTheCoarseGrid` and `ASourceInsideAWallsLayerOnItsFarSideSendsNoLightAcrossTheWall`, which lose their emitter between the rays.
- 12 cases of `VolumeSurfaceReadTests`: the small emitters across open air, the card seen nearly edge-on, and the large emitter near a receiver.
- `AShadowedRedStripSendsTheWallOnlyBounceLightOnEitherSideOfTheSnap` and `AWallBesideAShadowedRedStripGetsTheSameLightWhenTheCameraStepsAcrossASnapOfTheHalfMetreGrid`.
- With more than one ray per direction, `ARayThatHitsASmallLampTakesItsLightSpreadOverItsPlanesMaskAcrossLatticeShifts` reads ray 0 against the averaged field. It needs to read every ray.

## Files

- `pics/doorway-rows.png`: the picture above.
- `tables/doorway-main.txt`: main's share at each doorway offset.
- `tables/measure-k1.txt`, `measure-k2.txt`, `measure-k4.txt`, `measure-cone.txt`: each variant's doorway shares and corridor walks.
- `tables/corridor-main.txt`, `tables/corridor-own-level.txt`: the corridor walks of main and of the own-level walk with one ray. The report lines name no row. Rows that failed before their report are missing.
- `tables/volume-time.txt`: the volume time of each run, from tools/ab-timing.

## Dropped (2026-12-09)

The user chose the sweeps as the light volume's permanent transport, and the trace is dropped. `patches/` holds the uncommitted changes of the A/B trees: `ab-169-k1`, `ab-169-k2` and `ab-169-k4` apply to 842095011 on this branch, and `ab-169-main` (the doorway test's dumps) applies to main bd6eabef3. The cone variant B is on the branch `research-169-cone`.
