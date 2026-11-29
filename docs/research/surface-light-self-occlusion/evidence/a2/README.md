# Prototype of candidate A2 for issue #48 (2026-11-28)

The prototype is a research switch, `SURFACE_OWN_FACE`, on top of the fix of #49 (head 6400c7bb0). It is not in `src/`.

- The filter's final pass weights the lobe of a cell face that holds surface by the mean normal of the surfaces in it (`normalize(areaNormal)`), in place of the face's axis.
- A receiver reads, in each of the 8 cells of its trilinear read, only the lobe of its own cell face: the side of the largest component of its geometric normal. Where that cell face holds no surface, that cell keeps today's blend of three lobes weighted by n × n.

Files: [`../../tools/a2-switch.patch`](../../tools/a2-switch.patch) (the switch at 1), [`../../tools/a2-switch.py`](../../tools/a2-switch.py) (applies it at 0 or 1, and the two probes below), [`../../tools/a2-takes.cs.txt`](../../tools/a2-takes.cs.txt) (the measurement, 64 × 64 and 256 × 256, light volume only, no screen trace), [`../../tools/a2-take2.py`](../../tools/a2-take2.py) (take 2's numbers and crop). Raw numbers: [`takes.log`](takes.log) and [`take2.log`](take2.log).

## Take 1: the panel case

A one-sided white square, 0.6 m, at (0, 0.3, −1.3) m, with the normal of the 1:41 panel, (−0.39, −0.84, +0.38). A red emitter of 0.15 m and radiance 8 sits 0.84 m from it, above and beside it, where the cosine at the receiver is −0.28 (the near ceiling patch of the cockpit). The value is the mean red of the receiver's middle 70%, in the HDR.

| Case | What the true light is | Today (switch 0) | Switch 1 | Switch 1, own-face cells only |
|---|---|---|---|---|
| behind: the emitter alone | 0 (all of it is false) | 0.00467 | 0.00611 | 0.00523 |
| floor: the same and a white floor 0.8 m below | the floor's bounce | 0.01643 | 0.02028 | 0.01670 |
| mirror: the emitter mirrored to the front (cosine +0.28) | 0.02271 by arithmetic | 0.01088 | 0.00774 | 0.00528 |

- The switch removes none of the false light. It raises it by 31%.
- The bounce from the floor (floor − behind) is 0.01177 today and 0.01417 with the switch. In this scene the false light is 40% of that bounce today and 43% with the switch. So it is under the bounce here, with or without the switch, because the floor is large and white.
- The switch lowers the true front light by 29% (from 48% to 34% of the arithmetic).
- "Own-face cells only" gives no light to the cells that fall back to the blend. Those cells alone read the own lobe, and they give the emitter behind the plane (0.00523) the same light as the mirrored emitter in front (0.00528). The lobe weighted by the mean normal cannot tell the two apart here. The likely cause, which no probe here isolates: both sources lie in the octant (−x, +y, +z) as seen from the receiver, 16° on each side of its plane, and the sweep's 32 directions carry each source's light to the receiver through the same tilted directions, such as (−3, 1, 1)/√11 and (−1, 1, 3)/√11, whose cosines with the normal are both +0.21. This is the limit of the direction set that #48's CPU check found ("the direction count limits how sharp any cut can be"). In this scene, that limit holds all of the false light.

By lobe, today: −x 0.00333, −y 0.00002, +z 0.00134 (sum 0.00469). That is the pattern of the cockpit: the −y lobe, which the panel faces, adds nothing.

## Take 2: a curved surface

A white sphere of radius 0.5 m at (0, 0, −1.4) m, 256 × 256 pixels. "even": a red emitter of 3 m × 3 m behind the camera at z = +0.6 m, facing the sphere. "near": a red emitter of 0.25 m, 0.9 m from the sphere's center along (1, 0, 1)/√2. The table gives the largest change of red between two side-by-side pixels on the sphere, as a share of the pair's mean and in 8-bit levels. It counts only pixels whose normal lies within 72.5° of the view and whose red is at least 5% of the sphere's mean.

| Scene | Today | Switch 1 |
|---|---|---|
| even | 6.5% (6 levels) | 43.3% (33 levels) |
| near | 13.6% (5 levels) | 196% (18 levels) |

![today, switch 1, and the difference times 16; even light above, the near source below](take2-sphere.png)

The step is visible. In even light, the switch draws a dark band around the sphere where a pixel's own face changes from +z to a side face, and a hard edge at the band's inner rim ([crop, enlarged 3 times](take2-even-crop.png)). With the near source, a step runs across the lit side. Steps also appear inside a face, where a cell of the trilinear read falls back to the blend because its own face holds no surface.

## Result

On both takes, A2 as specified fails. It removes none of take 1's false light, it lowers the true front light, and it puts a visible step on a curved surface. #48's condition "no step when a normal turns" fails at 33 levels in even light.
