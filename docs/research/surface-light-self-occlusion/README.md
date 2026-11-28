# What a surface reads from the light volume at a cell face with surface (#49)

Issue #49: the final filter pass of the directional light volume gives a thin wall's unlit face the light of its lit face. The #42 research switch (commit 3aa8099ab) makes a cell face with surface read the one diagonal upwind corner, as the bounce pass does. This folder holds the test with a known answer that the brief asked for before any fix, and a third read that came out of it.

## The three reads

The final pass (`volume_filter.comp`, `finalPass == 1`) makes, for each cell and each of the six signed axis sides, the value that a surface on screen reads. For each of the 32 directions it needs the light that arrives at the cell.

- The old read (main): `incomingOf(volume.field[index])`, the sweep's blend of four upwind cells. For a direction such as (3, 1, −1), 6/9 of the blend comes from cells in the cell's own z layer.
- The upwind read (the #42 switch, the brief's settled fix): at a cell face whose bucket holds surface, `incidentAtSurface`, the outgoing light of the one upwind corner that lies across all three cell faces, `c − sign(step)`. Other cell faces keep the old read.
- The across-face read (a probe, [tools/probe-across-face.patch](tools/probe-across-face.patch)): at a cell face whose bucket holds surface, only the taps of the sweep's own stencil that lie across that face's axis (`q[axis] != c[axis]`), with the sweep's bilinear weights renormalized. For a direction whose major axis is the face's axis, all four taps cross, so it equals the old read. For (3, 1, −1) at a +z face, it keeps (x−1, y, z+1) and (x−1, y−1, z+1) with the weights 2/3 and 1/3.

## The scene with a known answer

All lengths are in cells of width c. The camera is at the origin and looks along −z. The scene has no lights, no ambient light and no environment.

- The emitter is a one-sided square of side 1c, radiance 8 in red, facing −z, at z = +3.68c.
- The receiver is a white box (base color 1, roughness 1, specular reflectance 0), 8c × 8c × 0.16c. Its front face is at z = −4.32c, so the distance between the planes is h = 8c.
- The irradiance from arithmetic at the plane point P that a pixel sees is E(P) = L ∫ h² / r⁴ dA over the emitter, by 64 × 64 midpoints. Both planes are parallel, so cos θ = h / r on both.
- The measured irradiance is π times the HDR red value: the receiver's outgoing radiance is ρ E / π with ρ = 1, in scene units at fixed exposure 0.
- At c = 0.25, 0.5 and 1 m the receiver reads only that grid. The numbers are identical at the three sizes, because the scene scales with the cell. The exception is the 120° view at 1 m, whose edge lies in the outer grid's fade.
- The large emitter is the same scene with a 16c × 16c emitter at z = +0.32c, h = 4.64c, and at h = 2c (0.25 m only, since the camera stands between the two planes).

| Scene | Exact | Old | Upwind | Across-face |
|---|---|---|---|---|
| small emitter, 60° view (±2.5c), mean E | 0.1103 | 0.1207 (+9.5%) | 0.0988 (−10.4%) | 0.1207 (+9.5%) |
| small emitter, center pixel, measured / exact | 0.1243 | 0.469 | 0.365 | 0.469 |
| small emitter, 120° view (±7c), mean (at 1 m) | 0.0624 | −1.5% (−4.2%) | −1.7% (−4.6%) | −1.5% (−4.2%) |
| large emitter 16c × 16c, h = 4.64c, mean | 19.37 | −4.9% | −4.4% | −4.4% |
| large emitter, h = 4.64c, central ±1c | 19.68 | −6.6% | −6.1% | −6.1% |
| large emitter, h = 2c (0.25 m only), mean | 23.90 | −11.4% | −8.7% | not run |

The thin wall (0.25 m grid): a 1 m × 1 m × 0.04 m gray wall (0.8) at z −1.12 to −1.08 m, lit on its far face by an orange star (1, 0.4, 0) of 3 W/m². The lit face's radiance is 0.8 · 3 / π = 0.764 in red. The camera looks at the unlit face from 1.08 m.

| Unlit face, red | Old | Upwind | Across-face |
|---|---|---|---|
| mean over the face (|x|, |y| < 0.48 m) | 0.0128 (1.67% of the lit face) | 0.00066 | 0.00066 |
| middle (|x|, |y| < 0.25 m) | 0.0164 | 0.0000 | 0.0000 |
| edge band (|x| > 0.40 m, |y| < 0.25 m), mean | 0.0109 | 0.0021 | 0.0021 |
| edge band, largest pixel | 0.0121 | 0.0032 | 0.0032 |

The upwind and across-face reads remove the light from the unlit face's middle. Over the whole face 5.2% of the old value stays, all of it in the edge bands. The #42 wall kept 3% because it is wider, so its bands weigh less. In the bands the surface's trilinear read blends in the cells beside the wall, which hold no surface and keep the old read. Issue #52 holds that residue. Issue #49's Expected (a face mean under 1% of the value before the fix) took its number from the middle of the #42 face. The line orchestrator replaced it with two bounds: the middle under 0.05% of the lit face's radiance and the edge band under 0.4%. `VolumeSurfaceReadTests` holds both bounds at each cell size.

## What causes the differences

- The upwind read takes the last hop from the diagonal corner, 1 cell sideways along each minor axis, instead of the 1/3 cell of the sweep's own slope. So each beam of a small source lands 2/3 cell too far along its travel. The receiver's middle, which lies between the beams, loses light.
- With a large emitter the field is smooth, so that shift does not matter. There the old read loses light, because 6/9 of its taps for the grazing directions pass through the receiver's own slab, which blocks part of them.
- The across-face read keeps the sweep's lateral position and drops only the taps in the cell's own layer. So it is as close as the better of the two other reads in every scene above.

## The decision and the second bounce

The project orchestrator chose the across-face read in both filter passes, as one function (scope (a)). The bounce pass's diagonal corner goes away with it. The condition: measure the second bounce's change first, and ship only the final pass if the second bounce's change is visible in the deck.

The second-bounce scene (0.25 m grid): the one-sided emitter of 1c (radiance 8 in red) lies in the receiver's plane, 3c to the side of a white receiver of 2c, and both face a white wall 7c away. The receiver cannot see the emitter, so its light is the wall's reflection: the volume's second bounce. The arithmetic: the wall's radiance is E_wall / π, with E_wall from the emitter on 96 × 96 patches (64 × 64 in the test), and the receiver's E is the integral over the wall. `evidence/mode*.log` hold the runs, with the probe of [tools/probe-modes.patch](tools/probe-modes.patch).

| Bounce pass / final pass | Receiver's mean E / arithmetic |
|---|---|
| today: diagonal corner / blend | 0.763 |
| across-face / blend | 0.943 |
| across-face / across-face | 0.943 |
| diagonal corner at surface in both (the #42 switch) | 0.716 |
| large emitter at h = 2c, across-face in both | 0.913 (today 0.886) |

The deck (`tools/deck-still.json`, 1280 × 720, render size 848 × 477, the automatic exposure, a frozen world), in scene-linear luminance (`tools/deck-compare.py`):

| Change | Frame mean | Largest tile (8 × 4) | Bottom tile row, the near floor | Per pixel, 1st / 50th / 99th percentile | Exposure |
|---|---|---|---|---|---|
| the bounce pass alone | +0.000000% | below 0.00001 | 0.00% | 0.00 / 0.00 / 0.00% | −3.1500 stops, as today |
| both passes | +0.178% | +4.29% (column 5, row 3) | +1.34, +2.12, +3.17, +3.80, +3.64, +4.29, +3.19, +1.96% | 0.00 / 0.00 / +4.76% | −3.1655 stops |

The second bounce's change is invisible in the deck. The deck's sources are neutral, so `restrainNeutral` keeps 2% of their bounce, and the second bounce of that is tiny. The whole change comes from the final pass, on the near floor inside the 0.25 m grid, and no pixel gets darker. [evidence/deck-difference-x16.png](evidence/deck-difference-x16.png) is the absolute difference of the display pictures times 16 (the exposure differs by 0.0155 stops there). [evidence/deck-bounce-only-difference-x16.png](evidence/deck-bounce-only-difference-x16.png) is the same for the bounce pass alone, and it is black.

## The deck before and after the fix

The full-art hangar deck (`tools/deck-still.json`, `demo-exit` at frame 500, the deck camera) at 1280 × 720 and the fixed exposure −3.1500351 stops, today's settled automatic value (`evidence/deck-*-exposure.json`): a frozen world, the capture c of three. Left: the base commit 8b0929e01 (`tools/deck.sh --base`). Middle: the fix at b0ea485ca. Right: the absolute difference of the two display pictures, times 16.

![the deck before the fix, after the fix, and the difference times 16](evidence/deck-triple.png)

In scene-linear luminance (`tools/deck-compare.py`), the frame mean rises by 0.178%. The largest tile (column 5, row 3 of 8 × 4, the near floor) rises by 4.29%. The bottom tile row rises by +1.34, +2.12, +3.17, +3.80, +3.64, +4.29, +3.19 and +1.96%. Per pixel, the 1st, 50th and 99th percentiles of the change are 0.00, 0.00 and +4.76%, so no pixel gets darker. Only the near floor inside the 0.25 m grid changes, and the edge of the change is the V of that grid's fade. The floor's own cells hold its slab, and the sweep's blend took 6/9 of the floor's grazing light through them. The single pictures: [before](evidence/deck-before.png), [after](evidence/deck-after.png), [difference × 16](evidence/deck-fix-difference-x16.png).

## Hardening of the fix

The fix: `sweepTap` and `majorAxis` in `volume.glsl` hold the sweep's stencil once, `volume_sweep.comp` uses them, and `incidentAcrossFace` in `volume_filter.comp` reads it in both filter passes. GLSL has no coverage tool here. Every changed line runs in every frame of every volume test, and the mutants below check that the tests notice a change of each one. [mutants.json](mutants.json) is the list (tools/mutate.py, the classes VolumeSurfaceReadTests and LightVolumeRenderTests), and `evidence/mutation-results-*.json` hold the results.

| Id | Line | Change | Result |
|---|---|---|---|
| F01 | volume_filter.comp 36 | keep only the own-layer taps | killed |
| F02 | volume_filter.comp 36 | keep every tap: the sweep's blend | killed |
| F03 | volume_filter.comp 41 | no scaling of the kept weights | killed |
| F04 | volume_filter.comp 16 | no coarse-grid light past the grid's edge | survived: judgment call |
| F05 | volume_filter.comp 79 | the final pass keeps the blend at surface | killed |
| F06 | volume_filter.comp 79 | the wrong face axis | killed |
| F07 | volume_filter.comp 55 | the bounce pass also for cell faces without surface | survived: equivalent |
| G01 | volume.glsl 44 | a tie of components goes to the later axis | survived: equivalent |
| G02 | volume.glsl 57 | swapped bilinear weights | killed |
| G03 | volume.glsl 59 | the tap downwind along the major axis | killed |
| G04 | volume.glsl 60 | the tap downwind along the first minor axis | killed |
| G05 | volume.glsl 55 | the slope 1/2 for every direction | killed |
| S01 | volume_sweep.comp 50 | the sweep reads downwind | killed |
| S02 | volume_sweep.comp 48 | the sweep keeps its taps of weight 0 | survived: equivalent |

10 of 14 killed, 3 equivalent, 1 judgment call.
- F07 is equivalent: `volume_source.comp` skips a bucket without area before it reads `volume.bounce[k]`, so the bounce value of a cell face without surface is never read.
- G01 is equivalent: only the diagonal directions such as (1, 1, 1) have tied components. Their slopes are 1 on both minor axes, so their one tap of nonzero weight is the corner one cell back on every axis, whichever axis is the major one. The sweep then visits the cells in slices along another axis, and each cell still finds that corner in the slice before it.
- S02 is equivalent: a tap of weight 0 adds 0 times a finite value. The sweep clamps the outgoing light to 65,504, and `parentOutgoing` reads stored values.
- F04 is a judgment call. The branch serves a cell face with surface on a grid's outer layer when light enters the grid from beyond that face. A receiver reads such a cell only inside the level's fade, where the coarser grid gives the rest of the light, and the sweep's own `upstream` keeps the same `parentOutgoing` (G05 and S01 reach it). The probe scene for a test, a wall that runs past the fine grid's side lit from beyond it ([evidence/edge-profile.log](evidence/edge-profile.log)), has light that rises 20% from pixel to pixel through the fade. So a dip of 10 to 15% there has no clean bound. The diagonal-corner read before the fix had the same untested branch.

## Files

- [tools/VolumeSurfaceReadMeasurement.cs.txt](tools/VolumeSurfaceReadMeasurement.cs.txt): the measurement test (`KnownAnswer`, `Wider`, `ThinWall`). Copy it into `tests/Tertius.Rendering.Tests/` as a `.cs` file and run it with `--filter-class "*.VolumeSurfaceReadTests"` and `ISSUE49_LOG=<file>`. It prints the numbers and asserts nothing.
- [tools/probe-across-face.patch](tools/probe-across-face.patch): the across-face read in the final pass, against main. [tools/probe-modes.patch](tools/probe-modes.patch): the four reads behind `#define READ_PROBE` (0 today, 1 across-face in the bounce pass only, 2 across-face in both, 3 the diagonal corner at surface in both).
- [tools/deck.sh](tools/deck.sh) renders the deck with its scene-linear frame, and [tools/deck-compare.py](tools/deck-compare.py) compares two of them.
- `evidence/old*.log` main, `evidence/new*.log` the upwind read, `evidence/face.log` the across-face read. `old.log` and `new.log` are the first runs: in `old.log` the chip lines still count the chip's own pixels. The chip lines in all logs show no step, because the chip (0.05c) missed every raster sample of the volume, so they measure nothing.
