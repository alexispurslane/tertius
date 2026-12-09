# Issue #185: straight-bordered regions on an open floor

This report records the attempt to remove the straight-bordered regions that the light volume draws on an open floor (#185). No variant met the bar, so nothing from this branch ships. #185 stays in Backlog until #191 brings more light to the floor.

## Terms

- **Volume light**: the light volume's diffuse light on a surface, as the per-pixel read gives it (`applyLightVolume`), before the composite.
- **Hard edge**: a pair of neighbor pixels whose volume light differs by more than 1/4 of the larger value. Counts come from the volume-only view of walk frame 163 (`tools/walk163.json`, frame `cockpit-000163`).
- **Open floor**: the floor pixels away from the walker's contact shadow.
- **Plane**: one of the at most 6 surface planes that a light volume cell keeps (#146). Each plane has a 4×4 **touch mask** (the columns the surface crosses), a **center mask** (the columns whose centers the surface covers) and a **read mask** (center mask, plus touched columns that are not near the plane's edge).
- **Contour**: the outline of a plane's read mask in the plane.
- **Penumbra inside the contour**: a plane that blocks a line by degrees when the line passes within a bundle's width inside the contour, not only outside it.
- **The bundle**: a corner's line in the read stands for the bundle of lines from the read's start to the corner's cell. Its box half-width is r = max(0.5, 2·W·t·sqrt(1 + slant²)) mask columns, where W is the corner's cell size in plane cells and t is the line's fraction at the plane.

## Finding

1. Every hard edge on the floor of frame 163 comes from level 2, the 1 m grid. On main, `tools/levattr.py` counts 0, 37 and 1332 hard edges for levels 0, 1 and 2.
2. A plane hides a corner from a place by a step. The step moves with the place in 1 m cells, so the floor draws straight borders at the 1 m scale.
3. The borders go away only with a penumbra inside the contour (variant v2). Variants that soften only outside the contour stay near main.
4. A penumbra inside the contour leaks light into a closed box. Under the box's (+x, +z) bottom corner, the floor reads 0.0146 red against 0.0006 on main (pin 0.0005 to 0.001). Two faults cause this:
   - At a box's convex corner, the read mask's contour stops half a column short of the real face. The bottom wall's outer face has a full touch mask but a 3×3 read mask. The bundle's box (r about 1 column) then reads partial cover inside the real surface: the outer face blocks 0.544, the inner face 0.594.
   - At the concave junction, the partner plane that would close the contour is missing. Cell (5,3,4) on the 0.25 m grid holds 7 planes, and the cell keeps 6.
5. A closure-aware read (option 3) would need a contour that is exact to well under a column and every junction plane kept. Neither holds, so option 3 fails. Variant v8 tried it with concave-junction cuts and still leaked 0.0104.

![Volume-only floor of frame 163 with hard edges in red: main (top), v2 (middle), v6 (bottom)](pictures/floor-main-v2-v6.png)

The picture shows the volume-only view of frame 163 at 4× gain, with hard edges in red. v2 (middle) removes the clusters at the lower left of the floor. v6 (bottom) keeps most of main's borders.

## Variants

All variants change only `cellPlanesPass` and the bundle's read in `volume.glsl`. None changes `parentOutgoing` or the composite line of `applyLightVolumeSplit` (#189 owns them). The shader files are in `variants/`.

| Variant | What it changes | Floor hard edges | Open-floor hard edges | Closed box (pin 0.0005–0.001) | Other guards |
|---|---|---|---|---|---|
| main | none | 1367 | 514 | 0.00069 holds | hold |
| v2 | symmetric box mapping, box cut to the cell, end and seam fades on the whole block | 823 | 334 | 0.0104 leaks | plate tests of the hand-down guard and pins at a wall's end fail |
| v3 | box open past the cell, outer mapping, max(bare, box), seam fade on the box only | 1350 | 513 | holds | |
| v5 | box cut to the cell, outer mapping, max, seam fade on the box only | 1321 | 493 | holds | |
| v2max | outer mapping, box cut to the cell, max(bare, box), seam fade on both | 1118 | 434 | | |
| v6 | v2max with the seam fade from half the margin | 1180 | 439 | holds | #181's leg-penumbra guard (PlaneSlab) and the hand-down in-part guard fail |
| v7 | count of entered solids | 873 | 386 | 0.0104 leaks | room walls are slabs: a line enters and leaves the wall |
| v8 | v2 plus concave-junction cuts, seam fade from half the margin, end fade full at half the clearance | 923 | 377 | 0.0104 leaks | |
| v9 | v8 with bare handed-down lines | 923 | 377 | 0.0104 leaks | |

An empty cell was not measured. A variant that ended the end fade on the whole block, including the bare line, broke the floor face of the closed-box guard.

### Register cost

On main, the leaving-light shader uses 192 VGPRs, 8 waves and 12167 instructions on aleph's RX 9060 XT. 192 is a cliff: any addition goes to 252 VGPRs and 6 waves. Loading the field points per use brought the bundle branch back to 192 VGPRs, 8 waves and 11814 instructions. `tools/regs.sh` measures a build.

## The floor tests

`LightVolumeOpenFloorTests` reads the volume light on a white floor at places 1.7 mm apart along four lines that cross the 1 m grid's cell borders beside a leg, near a lit panel.

- `AnOpenFloorsLightHasNoStepAsAPlaceMovesAcrossTheCellsBorders` puts the floor at −1.33 m, 0.17 cell or more from every grid's cell centers. On main the largest step is 0.019 against the limit 0.075, so the test is green on main. v2 fails it in the "lamp" case (0.092 at x = 4.198 m, beside the leg). So this simple scene does not show #185's borders. They need the walk's geometry.
- `AFloorOnTheCellCentersPlaneGetsTheLightOfTheCellThatHoldsALamp` puts the floor at −1.5 m, on the plane of the 1 m grid's cell centers. It is red on main: 77 places along x = 4.48 to 4.50 m read less than half the light of their neighbors 8 cm away. This is the side finding below.

At the round height, the open-floor test measured steps of 0.095 to 0.145 on main. Those steps were the edges of the side finding's crease, not #185's borders.

## Side finding: a field point under the floor

When a floor lies on the plane of the 1 m grid's cell centers, the planes move the field point of the cell that holds a lamp 0.16 m under the floor, to z = −1.661 m. That corner carries the brightest light (lobe 0.42, weight about 0.33), and the floor above never sees it. The floor's light falls to 0.0002 at x = 4.5 m, between 0.0077 at x = 4.42 m and 0.0049 at x = 4.62 m: a dark crease along the cell's column. #157 explains the move: the planes move the point "largest first", and the floor slab's bottom face moved it below.

An earlier note called this a 1% to 4% leak through the read's start slab. That was wrong. The hemisphere test sets the share of every corner behind the place's surface to exactly 0. The light values looked like a leak because `volumeBlendLobes` normalizes the light by the seen weight.

## Files

- `variants/`: the shader of each variant, and the C# copies of the plane read for v3 and v2max (`.cs.txt`, so they do not build).
- `tools/`: the run scripts (`run.sh`, `one.sh`, `rtest.sh`, `regs.sh`, which need `SCRATCH` and `TERTIUS_CONTENT_ROOT`) and the analysis scripts (`floor.py` counts hard edges, `levattr.py` gives each hard edge its level, `floorcrop.py` and `edgemap.py` draw the pictures).
- The branch's `volume.glsl` holds v2, with its tests and the C# copy in `tests/Tertius.Rendering.Tests/VolumePlanes.cs`.
- The research facts `BoxBlockers`, `InsideDump`, `InsideHandedDump` and `RedDump` in `LightVolumeWallSceneTests.cs`, `SharesDump.cs` and `BlockersDump.cs` dump the closed box's blockers and the lamp scene's shares.
