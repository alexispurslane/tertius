# Do movers block the light volume by their area? (#191)

Base: c2e7c2728 (the source of 11b0bf2b7). Measured on aleph on 2026-12-10. No engine code changed.

The design under test: surfaces at rest close a tap by its line, and movers close it only by the area that they cover. It needs the energy rule in `volume_prep.comp` to block each mover by its projected area, once, when no line stops at the mover.

**Result: it holds for a closed body narrower than a cell. It fails for a moving panel, for a one-sided mover seen from behind, and it falls short for a body near a cell wide. A moving door does not close its doorway, so the rule was not built.**

## Method

`MoverAreaProbe.cs.txt` is a test class for `tests/Tertius.Rendering.Tests`. It puts a black mover in open air. The field's w (the share of a direction's line that reaches the border) is then 1 wherever nothing blocks. The sum of 1 - w over the slice of cells past the mover is the area that the mover takes out of the light. The tables give this area over the mover's true silhouette along the direction. 1 is right.

`rest-mask-prototype.patch` is the rule without a threshold. The movers' mask bits go into a word of their own for each bin. The volume's own lines (taps, border taps, plane visibility, separation) and the field points test the bits of the surfaces at rest alone. The per-pixel read keeps all bits. `probe-base.txt` and `probe-prototype.txt` hold every row.

## A body in open air, 1 m grid, 16 random places

Mean over the places and directions of the group, with the lowest and highest in brackets. The 32 directions are (3, 1, 1) and its permutations, and the diagonals. None runs along an axis. Steep means mostly along x.

| Mover | Directions | Base | Area only |
|---|---|---|---|
| Card 0.5 m, two-sided, across x | steep +x | 2.51 (0.88 to 4.68) | 1.04 (1.01 to 1.10) |
| | tilted | 2.82 (0.02 to 6.07) | 1.01 (0.87 to 1.31) |
| | diagonal | 3.12 (0.00 to 4.83) | 1.02 (0.95 to 1.18) |
| Cube 0.4 m | steep +x | 2.59 (1.08 to 5.55) | 1.01 (0.86 to 1.16) |
| | diagonal | 2.30 (0.10 to 4.66) | 0.98 (0.83 to 1.14) |
| Leg 0.14 x 0.9 m | tilted | 4.81 (0.68 to 19.14) | 1.04 (0.91 to 1.36) |
| Person of 6 parts | tilted | 2.48 (0.56 to 4.35) | 1.11 (0.81 to 1.51) |
| Cube 0.8 m | diagonal | 1.59 (1.03 to 2.04) | 0.91 (0.73 to 1.04) |
| One-sided card facing +x | steep +x | 2.79 (1.01 to 4.62) | 1.01 (1.01 to 1.02) |
| | steep -x | 2.30 (0.00 to 4.01) | **0.00** |

- Straddling all three cell borders: the card reads 1.09 to 1.31, the 0.4 m cube 1.20 to 1.21, the person 1.12 to 1.52.
- The 0.8 m cube inside one cell reads as low as 0.52 along a diagonal. One likely reason is that its footprint along a diagonal is 1.92 cell faces and one cell's cover stops at 1.
- The person reads over 1. One likely reason is that the areas of parts behind each other add up.
- A one-sided mover blocks nothing from behind, because `planeRates` counts only the planes that face along the direction.

## A panel that fills a doorway

A closed room, 4 m a side, with a doorway 1 m wide. A door panel overlaps it by 5 cm. On the base, the room's transmission with the moving door is 0 in every row. With the area rule, over every direction into the room, as a share of the open doorway's light:

| Inner face of the wall at x | 0.25 m grid | 0.5 m grid | 1 m grid |
|---|---|---|---|
| 2.00 m | 6% | 5% | 3% |
| 1.87 m | 0% | 3% | 3% |
| 1.69 m | 2% | 0% | **60%** |

In the last cell of the table, the steep directions leak 0.0362 on average against 0.0607 with the doorway open, the directions along the wall 0.0009 against 0.0011, and the diagonals 0. The door covers 0.563 of the 1 m cell, and that cell passes exactly 0.437 of the light. The rest of the cell is wall at rest. The line takes the doorway as wholly open, so the wall's half and the door's half are not added up to 1. The highest single entry of any grid is 0.281, on the 0.25 m grid, along the wall.

A wide panel turned by 25° in open air passes 0.08 to 0.27 of the steep directions and 0.12 to 0.57 of the diagonals on the 1 m grid. The base passes 0 of both. A swinging door is such a panel. The class is relative to the camera's frame, so the ground under a flying shuttle is a mover too.

## A crate that stops

The 0.4 m cube takes 0.98 to 1.01 of its silhouette while it moves and 2.30 to 2.59 at rest, on average over the places. So its block jumps by about 2.3 to 2.6 times in the one frame where `AtRest` changes, and at single places by up to 6 times. The step on screen was not measured.

## The walk of #189

Largest step of the floor in levels of 255 (popsnap.py, snaps 7, 28, 48, 68, 89).

| Film | Snap 7 | 28 | 48 | 68 | 89 | Elsewhere |
|---|---|---|---|---|---|---|
| Main | 0.81 | 0.71 | 1.07 | 0.84 | 0.17 | 1.17 (frame 64) |
| Base | 2.74 | 3.06 | 1.42 | 7.25 | 5.04 | 9.65 (frame 77) |
| Area rule (prototype) | 2.87 | 3.13 | 1.67 | 5.86 | 1.98 | 2.71 (frame 74) |
| No mover in the volume at all | 4.03 | 3.37 | 2.15 | 6.42 | 1.81 | 2.52 (frame 73) |

- The last row leaves every mover out of the capture. The floor still steps by 2.52. So no rule for how movers block can reach main's 1.17 on this base.
- A patch of floor between the left rail and the yellow line carries much of the rest. It falls from 134 to 121 levels at frame 74, in the same frame in which the 0.5 m grid snaps, and it also changes by 5 to 8 levels between frames without a snap (75 to 76). Main shows no such step. The cause of the changes without a snap is not known.
- `feet-main-base-prototype.png` shows the feet. The shade under the feet is a little weaker with the area rule than on the base at frames 20 and 75, and the base is already weaker than main.
- `walk-main-left-prototype-right.mp4` shows main on the left and the prototype on the right, at 60 fps.

## An idea that keeps the good part (not built, not measured)

Let the movers close a tap by the share of its open cross-section that they cover: of a bundle of parallel lines through the tap, count those that the surfaces at rest leave open, and close the tap by the part of these that movers cross. A leg in open air closes its area. A door closes the whole doorway, because it crosses every line that the wall leaves open. A one-sided card counts from both sides. `keep` and `tapPass` already limit the sum of the pass and the cover to 1, so the cover should not count twice. The cost is more lines for the taps near movers.
