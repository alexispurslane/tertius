# #235 re-land: no shadow bias holds both the stairs and the closed box

All measurements ran on aleph (RX 9060 XT, RADV) on 2026-12-13. "Main" is cd27886c2, where #320 had reverted #313. The result: no point of the model below passes #235's gate, so main stays as it is. #235 needs a shadow test that does not depend on a depth bias.

## The model under test

The re-land combined two earlier changes:

- #313's receiver plane. In the cascade filter, each texel toward the light compares the map's depth against the receiver's own plane at that texel's center. Each texel away from the light compares against the receiver's own depth.
- #305's facing bias. In the shadow pass, a vertex whose normal faces the light moves away from it by B times the depth change per texel of a plane with that normal. A vertex whose normal faces away keeps its depth. Two-sided materials keep the rasterizer's slope bias of 0.5.

In this document, B is the facing bias in texels of slope. #305 used B = 2.5.

## Tests

A new GPU test, `ASunInFrontOfAStairOfBlocksLightsTheFootOfEachRiserWithoutAcne`, builds a stair as the boarding stair is built. Each step is a block that stands on the floor, 0.322 m lower than the block behind it and 0.4 m deep. So each block's back face lies against the riser of the block behind it, hidden below that block's tread. The sun stands in front of the stair. The test compares the lit pixels with the stair casting and with the stair not casting. Its limit is one changed pixel per thousand lit pixels, 38 of 38,674.

The earlier single-step test (`ASunInFrontOfAStepLightsItsCreasesWithoutAcne`) passed at B = 1.1, while the boarding film still showed teeth. The single step stands on a floor slab, so it has no hidden back face against a riser.

The block-stair test fails on main at three of its four suns. The orchestrator set the bar at those suns to "no worse than main".

| Sun, degrees up / round | Main | #313 alone | B = 1.1 | B = 2.5 | Bounded plane, B = 2.5 |
|---|---|---|---|---|---|
| 10 / 20 | 1307 | 1107 | 719 | 672 | 672 |
| 20 / 45 | 49 | 1136 | 689 | 67 | 67 |
| 30 / 70 | 447 | 1098 | 567 | 67 | 67 |
| 45 / 30 | pass | 824 | 393 | pass | pass |

The table gives changed pixels. At 20 / 45, main and the bounded plane show the same faint smudges at the risers' ends.

![The block stair, 30° up and 70° round: main, #313, B = 1.1 and the reference without casting](pictures/block-stair-30up-70round-main-313-b1.1-reference.png)

## The sweep

Each row ran the 77 cascade shadow tests and the 7 closed-box tests. "Star in the box" counts the pixels inside the closed box that the star lights with the probes and the ambient light off. "Probes" is the mean light inside the box after 240 frames with the probes on. Its bound is 1% of the closed forms' 0.077, which is 0.00077.

| B | Slope clamp | Shadow tests failed | Star in the box | Probes |
|---|---|---|---|---|
| 1.1 | 20 | 4 (block stair) | 0 | pass |
| 1.5 | 5 or 10 | 4 (block stair) | 76 | 0.0086 |
| 2.0 | 5 | 3 (block stair) | 168 | 0.0376 |
| 2.5 | 5, 10 or 20 | 3 (block stair) | 169 | 0.0354 |
| 2.5 | 2 | 4 (block stair, thin slab) | 48 | fail |
| 2.5 | 1 | 8 (block stair, thin slab, single step) | 19 | fail |
| 2.5 | 0.5 | 10 (block stair, thin slab, sphere, single step) | 0 | pass |

The slope clamp is the steepest receiver plane that the filter extrapolates, as a tangent. Main's value is 20. Clamps of 5 and 10 changed no count.

Main's own box leaks 11 pixels, and its probe value is 0.059 (#305's measurements on 2b5a5135d and 5b8c739aa).

## The two best points

| | B = 1.1 | B = 2.5 |
|---|---|---|
| Boarding stairs, frame 150 | Teeth at each riser's foot, smaller than #313's | Clean |
| The pad's sunlit edge on the slab | Jagged | Smooth |
| Star in the closed box | 0 pixels | 169 pixels along one inner vertical edge |

From left to right: main, B = 1.1 and B = 2.5.

![The boarding stairs at frame 150: main, B = 1.1 and B = 2.5](pictures/stairs-frame150-main-b1.1-b2.5.png)

![The pad's edge at frame 150: main, B = 1.1 and B = 2.5](pictures/pad-edge-frame150-main-b1.1-b2.5.png)

The box's direct light at B = 2.5, with the luminance multiplied by 40:

![The closed box at B = 2.5](pictures/closed-box-direct-light-b2.5-x40.png)

The full-size difference images subtract main's frame 150 from the fix's. Gray 128 is no change, and each level of change moves a pixel by 8 levels.

- [B = 1.1](pictures/diff-boarding-frame150-b1.1.jpg): the risers' feet and a dashed line along the pad's edge.
- [B = 2.5](pictures/diff-boarding-frame150-b2.5.jpg): neither.

Both points change the porch's shadow on the hull's side in the same way. The screen probes' noise makes the rest of the difference.

## Why no bias works

- **The teeth.** At a riser's foot, the filter's taps toward the light reach the tread below. With the sun round the side, the tread lies nearer the light than the riser's plane. Only a tread bias about as large as the filter's reach, 2.5 texels, moves the tread back far enough. Main's bias of 2.5 on every face does the same.
- **The box leak at B ≥ 1.5.** The receiver is the back wall's inner face, which the star meets at a cosine of 0.18, so its plane rises steeply toward the light. At the corner, the side wall's lit outer face moves back behind the side wall's own inner face, which faces away from the star and keeps its depth. Then the map holds only that inner face, and the steep plane passes it.
- **Why the plane must stay.** The faces that lie hidden against a lit face need it: the pad's bottom on the slab, and each block's back face against a riser. Without the plane, #305 put stripes on the pad.

## The bounded plane

One more round tested a bound on the plane: the plane serves a receiver only if the map leaves the receiver lit at its own place. The bound read the four texels around the lookup with one gather, and the plane was used only if none of them held a caster nearer the light than the receiver. (A first try read only the texel that contains the lookup. The star then lit 99 pixels in the box at B = 2.5 and 27 at B = 1.5.)

At B = 2.5 the bounded plane closed the box and passed every shadow test except the block stair at the suns above. Its boarding stairs at frame 150 are clean:

![The boarding stairs at frame 150: main left, bounded plane right](pictures/stairs-frame150-main-bounded.png)

But its [full-size difference image](pictures/diff-boarding-frame150-bounded.jpg) shows three new faults. Each picture shows main, the bounded plane and plain B = 2.5, from left to right.

![Mottle on the shuttle's grille](pictures/grille-frame150-main-bounded-b2.5.jpg)

![Diagonal acne on the hull's lower right panel](pictures/hull-frame150-main-bounded-b2.5.jpg)

![A jagged edge on the floor's shadow](pictures/floor-shadow-edge-frame150-main-bounded-b2.5.png)

On a curved or normal-mapped receiver, the receiver's own texels can hold its own surface a little nearer the light than the lookup. The bound then switches the plane off, and the acne that the plane removed comes back. This explanation fits the pictures, but no test confirmed it.

`bounded-candidate.patch` is the working tree of this round against d3358e4c8, which is main with #313 restored. It holds #305's change, the bounded plane at B = 2.5 and the block-stair test. Lines marked SCRATCH are scratch edits for the measurements.

## Conclusion

A depth bias must be about as large as the filter's reach to cover a concave crease such as a riser's foot. At that size it moves a thin wall's lit face behind the wall's far face. The receiver plane fixes hidden faces but passes such a wall where a steep receiver meets it. Every variant traded one visible fault for another. A shadow test that does not depend on a depth bias, such as a ray toward the light, removes the whole class.
