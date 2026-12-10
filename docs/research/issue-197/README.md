# Light past the light volume's reach: two prototypes (#197)

Neither prototype is ready. The read by place (design A) is the better base, but it makes the band inside the ship much worse in the #189 walk, and the cause is known. The fourth grid (design B) moves the band outward, leaks, flashes and costs more memory.

## Terms

- The reach: pixels read the light volume to 6.5 m from the camera and fade out of it by 7.5 m. The volume's box ends at 9 m. Every distance is the Chebyshev distance, the largest of the three axes' distances.
- The base: #191's branch at 17fa3e53d. Past the reach, a pixel there reads the diffuse light of the environment map that was captured at the eye.
- The far store: a cube of the diffuse light that leaves the surfaces around the eye, 128 texels a side.
- The reference: the far store captured again with the eye 0.1 m above a floor point, summed over the floor's hemisphere. It holds direct light and one bounce. Design A's own walk computes that bounce, so the reference is not fully independent of A. `reft2.py` also prints the ratio to the map captured there, which holds direct light alone.

## The designs

| Name | What a pixel past the reach reads |
|---|---|
| A with the volume | A sum over the 32 sweep directions. A line that enters the volume's box takes the volume's field there. The rest comes from a walk through a copy of the far store that also holds each surface's distance. |
| A, eye only | The same sum, but every line takes the walk through the far store's copy. `TERTIUS_RESEARCH_P=2` selects it. |
| B | A fourth grid with 2 m cells, which reads to 13 m and fades by 15 m. Past that, the eye's map as on the base. |

`TERTIUS_RESEARCH_197=A` or `B` at build time selects a prototype. Unset builds the base.

## Result

| | A, eye only | A with the volume | B |
|---|---|---|---|
| #189 walk, frame 30, floor at 7 to 9 m, ratio to the reference (base 0.13 to 0.30) | 3.9 to 16 | 0.74 to 11 | 0.02 to 0.04 |
| Exit cabin, floor at 7 to 16 m (base 9.4 to 42) | 0.19 to 3.7 | 0.60 to 4.4 | 0.04 to 0.11, then 31 at 16 m |
| Orbit cabin, 7 to 16 m (base 0.07 to 0.33) | 0.98 to 1.6 | 0.83 to 1.6 | 0.88 to 1.07, then 0.10 at 16 m |
| Deck, 7 to 16 m (base 0.70 to 0.82) | 0.65 to 0.79 | 0.65 to 0.78 | 0.60 to 0.82 |
| Hand-off, tick 540, 7 to 16 m (base 0.19 to 0.50) | 0.99 to 1.6 | 0.90 to 1.4 | 0.68 to 1.08, then 0.19 at 16 m |
| Closed hall of 16.6 m, lamp off: mean level of 255 (base 0.02) | 0.02 | 0.02 | 17.6 |
| Closed hall turned by 30 degrees, lamp off: mean, largest (base 16.8, 66) | 2.6, 32 | 2.6, 13 | 13.4, 84 |
| Largest step at a grid snap in the walk, levels of 255 (base 1.2) | 1.2 | 8.8 | 90 |
| GPU time against the base: deck, exit cabin, crowd | +0.78, +0.19, +0.46 ms | +2.08, +1.85, +2.42 ms | +0.62, +0.79, +1.00 ms |
| The same as a share of the 8.6 ms budget | 9%, 2%, 5% | 24%, 22%, 28% | 7%, 9%, 12% |
| Whole frame: deck, exit cabin, crowd (base 6.96, 8.07, 7.09 ms) | 7.75, 8.27, 7.55 ms | 9.04, 9.92, 9.50 ms | 7.58, 8.86, 8.09 ms |
| Added memory, by arithmetic | 2.1 MB | 2.1 MB | about 21 MB |

![The floor rows as a ratio to the reference](pictures/floor-rows.png)

The gray band is a factor of 2 around the reference. The violet band is the fade at the reach, and the dotted line is the box's face.

## The error in levels of 255

Rec. 709 luma of the indirect diffuse light alone, without bloom, at the base's settled exposure. `levels.py` turns the reference's light into a level through the pairs of light and level that the four builds give at the same distance. The last column is the share of the reference's light that comes from surfaces inside the box.

| Scene (base's exposure in stops) | Distance | Base's error | A, eye only | A with the volume | B | From inside the box |
|---|---|---|---|---|---|---|
| Exit cabin (-0.004) | 8 m | +150 | +33 | -4 | -8 | 48% |
| | 11 m | +175 | +13 | +51 | -14 | 34% |
| | 16 m | +153 | -7 | 0 | +153 | 22% |
| Orbit cabin (4.102) | 8 m | -40 | +9 | 0 | 0 | 49% |
| | 11 m | -42 | +7 | -1 | -4 | 26% |
| | 16 m | -23 | +24 | +23 | -23 | 7% |
| Deck (-3.147), reference extrapolated | 8 m | -3 | -5 | -6 | -5 | 0% |
| | 11 m | -5 | -7 | -7 | -8 | 0% |
| Hand-off, tick 540 (-6.221) | 8 m | -25 | +13 | +8 | -2 | 43% |
| | 11 m | -30 | +5 | -3 | -11 | 20% |

## Why A fails in the ship

![Frame 30 of the walk at 4.043 stops, full picture above, indirect diffuse light below](pictures/walk30.jpg)

The walk reads a coarse mip of the far store's copy where a direction's cone is wide. Near the windscreen, one coarse texel holds both the sunlit ground outside and the dark wall beside the glass. The walk meets the wall and takes the texel's mean light, so the wall sends the ground's light into the ship.

![The indirect diffuse light by the mips that the walk may read](pictures/walk30-mips.jpg)

- All of the added light comes from surfaces that the walk meets. The light past the walk's end is 0.006.
- At 9 m the floor gets 9.9 with every mip, 3.0 with mips 0 to 2 and 0.34 with mip 0 alone. The reference is 0.62.
- Mip 0 alone is no fix, because 32 thin lines give hard streaks.

A coarse texel must therefore keep the light of surfaces at different distances apart. This is not built, so its picture and its cost are unknown.

## What else is wrong

A, eye only:

- It steps every 24 frames in the films, by up to 20 levels in the hand-off film and 7 in the walk. The cause is the maps' refresh: one face is drawn again every 24 frames, and the copy takes it at once. With `TERTIUS_RESEARCH_EVERY_FACE=1` those steps go away. The base blends its diffuse map over one turn of the faces, and the copy needs the same.
- The floor's light doubles at the reach in the orbit cabin (0.0030 to 0.0061) and in the exit cabin (0.48 to 1.0). The base goes from 0.0035 to 0.0003 and from 0.50 to 5.7.
- The lit halls show a brighter band past the reach and bright spots on the far wall.
- It misses the issue's factor of 2 in the exit cabin. Against the map captured at each floor point it is at 2.9 to 4.5 times from 7 to 10 m and at 0.27 at 16 m.

A with the volume adds hard-edged lines on walls and pops at the grid's snaps, because it reads the raw field and #191's snap blend smooths only the filtered lobes. It is over the budget in all three timed scenes.

B:

- The band moves to 13 to 15 m. The exit cabin's end wall is white behind a black floor.
- Sunlight enters the closed 16.6 m hall.
- Walls in the walk jump by up to 90 levels at two snaps of the 1 m grid (frames 68 and 89). The snap blend covers only the outermost grid, so the 1 m grid has none in B. A blend would spread the jump over 8 frames, but the wall would still turn from gray to white.

![B in the walk around its two jumps](pictures/walk-b-flash.jpg)

## Pictures and videos

Each still is at its own build's settled exposure. Stops, in the order main, base, A eye only, A with the volume, B:

| Picture | Stops |
|---|---|
| [Orbit cabin](pictures/orbitcabin.jpg) | 4.209, 4.102, 4.161, 4.185, 4.170 |
| [Exit cabin](pictures/cabin.jpg) | 0.194, -0.004, 0.895, 0.846, 0.113 |
| [Deck](pictures/deck.jpg) | -3.138, -3.147, -3.291, -3.291, -3.027 |
| [Hand-off, tick 540](pictures/handoff540.jpg) | -6.221, -6.221, -6.289, -6.284, -6.229 |

- The two forms of A: [exit cabin](pictures/cabin-two-forms-of-a.jpg), [orbit cabin](pictures/orbitcabin-two-forms-of-a.jpg).
- The halls with the [lamp off](pictures/halls-dark.jpg) and [on](pictures/halls-lit.jpg). `o` is the base, `n` A eye only, `a` A with the volume and `b` B. Each build settles its own exposure, and the dark take keeps the lit take's.
- The videos in `video/` play at game speed, 60 frames a second, with the base on the left. The walk is held at 4.043 stops and the hand-off at -6.221 stops.

## Method and limits

- Timing: `tools/ab-timing/ab_run.sh`, 5 interleaved runs on the RX 9060 XT under the exclusive GPU lock, 1920 x 1080 output at the render scale of 2/3. The clocks were not logged. `compgen` is missing in the dev shell's bash. Main is within 0.13 ms of the base.
- The walk's reference is used to 9 m. From 10 m on, the point lies at the console, and the capture can start inside it.
- Inside the reach in the walk, at 3 to 6 m, every build gives 0.01 to 0.07 of the reference. The cause is not known. It can be the volume or the reference.
- The readout's steps are about 6% of the light.
- A thin bright line at the right edge of the straight halls is in every build, the base included. It sets their largest level to 255, so the table gives only the mean for the 16.6 m hall.
- The hand-off and the deck have no reference film, only the stills' floor rows.
- A takes the tracer's compute stage to 17 sampled images. The Vulkan specification guarantees 16.
- A leaves out the stars' mean light. The specular light is unchanged (#112).
- The renderer's full test suite was not run on the prototypes.

The scripts of #189 (`docs/research/issue-189/scripts`) give the stills and the walk. `scripts/` holds the rest, and `tools/` the tools that made the tables.
