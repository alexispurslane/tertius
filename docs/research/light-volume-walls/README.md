# Light-volume walls: the prototype of #47

This folder records part 1 of issue #47, "keep a wall's two sides apart in the directional light volume". The design is
the wiki page light-volume-walls. The prototype sits behind one research switch, `TERTIUS_LIGHT_VOLUME_WALLS=1`
(`RendererOptions.LightVolumeWalls`). The source pass computes the links. Part 2 removes the switch.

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

## Test results

Each "off" value comes from the head at the start of the work (`runs/red-start-head.log`) or from a switch-off run
(`runs/walls-0.log`). Each "on" value comes from `runs/walls-1.log`. A range covers the three cell sizes 0.25, 0.5 and
1 m.

| Test (VolumeWallTests) | Off | On | Bound |
|---|---|---|---|
| Closed box, walls inside cells: near face outside / inside | 1.5e-5 | 1.2e-7 | < 1e-3 |
| Closed box, walls on cell borders | 4e-8 | 0 | < 1e-3 |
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

## The closed box leaks onto a floor

The test of the closed box measures only the middle of the near wall's outer face. The pictures put the same box (0.5 m
cells) above a gray floor. With the switch on, red light from the emitter inside the box shows on the floor under the
box and in front of it. With the light volume off, no red shows. So the volume carries the red light.

Red excess (red minus green, 8-bit codes) of the pictures:

| Picture | Off: pixels over 20 / sum over 5 | On: pixels over 20 / sum over 5 |
|---|---|---|
| Near view, floor 0.5 cells under the box | 45,694 / 3.70M | 30,834 / 2.81M |
| Near view, floor 1.6 cells under | 53,063 / 2.72M | 24,280 / 1.68M |
| Far view (only the 0.5 m grid holds the box), floor 1.6 cells under | 62,698 / 3.82M | 26,124 / 1.61M |
| Far view, box and floor raised 0.4 cells | 64,637 / 4.04M | 16,296 / 1.07M |
| Far view, light volume off | 0 / 0 | |

Under the switch, the summed red excess drops to 26% to 76% of today's. The far view shows that the edge between two grid levels does
not cause it. When the bottom wall lies at 0.7 to 0.86 of its cell, the reference point of its cell lies below the box.
Raising the box puts the wall at 0.1 to 0.26 of its cell, and the leak drops by a third. It then remains at the box's
bottom edges. The cause is not found. The next step is to read the filtered field of the cells around the box and find
the first outside cell that holds red light.

## Open questions of the design

1. **The rectangle rule at a box's edges and corners.** The closed boxes of the tests pass at 1e-7 or 0 on the near face.
   The floor pictures above leak at the bottom edges, so the rule (or another part) leaves a gap there. At a wall's end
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
   | Cockpit at 1:41 | 5,389,552 | 4,584,164 |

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

The three films are means of 120 frames at the fixed exposure of the #20 study. All three use the unfixed shuttle of this
worktree's content folder (model.glb SHA-256 796463e0bfdf). "today" is the switch off with the glow restrained. "off"
and "on" send the glow in full (`TERTIUS_VOLUME_GLOW_IN_FULL=1`). The numbers are mean RGB differences in 8-bit codes,
from `tools/cockpit_regions.py`.

| Film | Dark canopy | Overhead panel | Left wall | Cabin floor | Console |
|---|---|---|---|---|---|
| off − today | +21.0, +20.2, +14.3 | +42.4, +41.1, +31.4 | +12.9, +12.9, +10.5 | +29.9, +31.4, +30.9 | +13.2, +11.7, +9.2 |
| on − today | +13.0, +12.5, +9.1 | +62.8, +61.6, +49.6 | +9.0, +9.1, +7.4 | +6.7, +6.9, +6.2 | +5.1, +4.7, +3.7 |
| on − off | −8.0, −7.7, −5.2 | +20.4, +20.5, +18.1 | −3.9, −3.9, −3.1 | −23.2, −24.4, −24.7 | −8.1, −7.1, −5.5 |

The switch removes 78% of the floor's rise, but the floor still rises 6.7 codes above today (the bound is 3.5). The
overhead panel gets 20 codes more than with the switch off. Its cause is not found: it can be the wash that the switch
restores, or the leak of the closed box above.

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
- **The research flag "glow in full"** (`TERTIUS_VOLUME_GLOW_IN_FULL=1`) sends emission unrestrained, for the cockpit
  pair.

## Files

- `evidence/`: the picture pairs as JPEG sheets, off on the left and on on the right. The far-novolume sheet has the
  light volume off on the left.
- `runs/`: the logs of each GPU take.
- `tools/takes.sh`: the takes (tests, pictures, cockpit, deck). `tools/cockpit_regions.py`: the region means.
  `tools/cockpit.json` and `tools/deck-counts.json`: the demo scripts.
- The full PNGs are in `captures/issue47/` of the worktree, which git ignores.
