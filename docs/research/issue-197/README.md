# Light past the light volume's reach: two prototypes (#197)

Neither prototype is ready. The read by place (design A) was also tested at its best, at any cost. It beats #191's branch in the exit cabin, the walk and the halls. It fails narrowly in the orbit cabin, where its line across the floor is a little sharper than the band of #191's branch. In the exit cabin the eye's map cannot give it most of the light. The fourth grid (design B) moves the band outward, leaks, flashes and costs more memory.

The second run, in the next two sections, tested A's ceiling and replaced the reference. The sections after them are the first run. Their ratios use the old reference.

## The ceiling of A, eye only

The ceiling build replaces the 32 cones with thin lines that read mip 0 at every texel that they pass. The surfaces' own bounce (`farAround`) takes the same lines, 256 per texel. `TERTIUS_RESEARCH_P=3` selects it. A still is the mean of 24 frozen captures with 64 lines each, so it has 1536 lines per pixel. All stills here are held at the settled exposure of #191's branch: walk 4.043 stops, exit cabin -0.004, orbit cabin 4.102.

![The orbit cabin's floor](pictures/ceiling-orbitcabin-floor.jpg)

| Scene | Picture of the ceiling against #191's branch |
|---|---|
| [Orbit cabin](pictures/ceiling-orbitcabin.jpg) | Worse by a little. A line crosses the whole floor at the reach, and the room's ceiling is darker. #191's branch has a softer dark band, plainest at the sides. |
| [Exit cabin](pictures/ceiling-cabin.jpg) | Better. The white end wall is gone. A soft change stays at the reach, and the person loses color. |
| [Walk, frame 30](pictures/ceiling-w30.jpg) | Better on the walls and the ceiling, the same on the floor. The walls show fine speckles. |
| [Lit closed halls](pictures/ceiling-halls.jpg) | Better at the reach. The turned hall shows bright speckles and a leak in a corner. |

The floor's step is its median level (of 255) at 7.5 to 8 m minus that at 6 to 6.5 m, as in `docs/research/issue-191/band-stills`. The edge is the largest change over 0.5 m between 5.5 and 9 m, minus the mean change there. A part of each step is real.

| Floor, part of the picture's width | Step: main | #191's branch | Ceiling | Edge: main | #191's branch | Ceiling |
|---|---|---|---|---|---|---|
| Orbit cabin, 0 to 0.2 | -5.9 | -19.9 | +10.0 | -1.2 | +2.6 | +4.7 |
| 0.2 to 0.4 | +5.0 | -8.0 | +15.0 | -2.2 | -2.8 | +4.3 |
| 0.4 to 0.6 | +11.0 | +0.7 | +18.0 | -1.3 | -3.0 | +2.8 |
| 0.6 to 0.8 | +5.8 | -7.2 | +14.4 | -1.3 | -3.0 | +4.2 |
| 0.8 to 1 | -5.9 | -19.9 | +9.2 | +0.9 | -3.3 | +5.3 |
| Exit cabin, 0.2 to 0.4 | +107.5 | +141.0 | +64.4 | +37.0 | +49.8 | +23.3 |
| 0.4 to 0.6 | +94.7 | +114.4 | +31.4 | +27.3 | +36.6 | -8.6 |
| Walk 30, 0.2 to 0.4 | +88.7 | +69.9 | +70.5 | +37.9 | +27.4 | +25.7 |
| 0.4 to 0.6 | +55.2 | +34.9 | +35.7 | +17.5 | -9.7 | -9.1 |
| 0.6 to 0.8 | +86.3 | +64.7 | +65.9 | +36.2 | +23.6 | +21.8 |

`ceiling-band.txt` also holds the walls, the ceilings and A, eye only.

The halls are single captures with 64 lines, each at its own build's exposure, so part of their noise is the take's. With the lamp off, the turned hall's mean level is 6.7, against 16.8 on #191's branch and 2.6 with the cones.

The ceiling has two separate causes of error. `seen.py` measured the first with the path tracer alone, so neither the shader nor the map's resolution matters there.

| Floor, 7 to 12 m | Light from surfaces that the eye sees | Light along lines that the eye sees whole |
|---|---|---|
| Exit cabin | 77 to 94% | 3 to 5% |
| Walk, frame 30 | 53 to 87% | 50 to 86% |
| Orbit cabin, without Earth | 97 to 99% | 97 to 99% |

1. The eye's map holds one distance per direction. In the exit cabin the light comes from sunlit surfaces about 100 m away, through the glass. On its way to the floor it passes behind parts of the ship that the eye sees first. The map cannot tell whether such a line is open. The walk must lose that light or leak.
2. The volume's side of the reach is too dark. In the orbit cabin the floor should get 0.0054 at 6 m from paths that meet at most two surfaces. The volume gives 0.0030. (This report first said 0.0085. #208 found that the tracer's sun lit a strip of a few millimeters on the outer window sills, which the engine cannot resolve. The 0.0075 at 8 m below comes from the same runs, so it is too high as well.) The ceiling gives 0.0058 at 8 m, where 0.0075 is right. So the line appears because the far side is closer to right than the near side. These values also leave out Earth, the sunlit planet below the cabin, so they hold for the cabin's lamps alone. With Earth's light, the floor's first four cells (2.5 to 5.5 m) get 0.26 from paths that meet at most two surfaces and 0.67 in all, and the volume gives 0.0038. Earth gives 98% of the light, and both sides of the reach miss it (docs/research/issue-208, "The reference of the orbit cabin was wrong twice"). In the walk the volume holds 0.12 to 0.15 of all traced light at 3 to 6 m.

The second cause applies to every design: a read past the reach that is right makes a step wherever the volume is wrong.

## The path-traced reference

`tools/path-tracer/pt.cpp` is #191's CPU path tracer, made independent of the scene. It traces the frame's own triangles, lights and textures. Glass is open. The sky and the haze are black or absent in all three scenes, so no sky term is missing. Each floor point has 2 million paths. The values are E / pi on a white surface.

| Floor | Traced | Old reference / traced | #191's branch / traced | A, eye only | A with the volume | B | Ceiling |
|---|---|---|---|---|---|---|---|
| Walk 30, 3 to 6 m | 0.20 to 0.21 | 2.6 to 3.7 | 0.12 to 0.15 | 0.13 to 0.47 | 0.13 to 0.19 | 0.05 to 0.15 | 0.12 to 0.15 |
| Walk 30, 7 to 9 m | 0.24 to 0.56 | 1.3 to 3.4 | 0.33 to 0.48 | 11 to 21 | 2.8 to 15 | 0.03 to 0.07 | 0.20 to 0.47 |
| Exit cabin, 7 to 16 m | 0.12 to 0.20 | 1.1 to 1.6 | 12 to 54 | 0.30 to 5.0 | 0.85 to 5.4 | 0.04 to 0.40, then 50 | 1.97 at 7 m, then 0.08 to 0.11 |
| Orbit cabin without Earth, 7 to 16 m | 0.016 to 0.020 | 0.18 to 0.32 | 0.02 to 0.09 | 0.24 to 0.38 | 0.21 to 0.32 | 0.18 to 0.29, then 0.02 | 0.24 to 0.36 |

What still stands from the first run:

- The order of the builds in the walk and in the exit cabin stands. A, eye only is worse in the walk than the old ratios said.
- The exit cabin's ratios stand within a factor of 1.6.
- The orbit cabin's ratios near 1 do not stand against all traced light. The old reference holds one bounce, and most of the light there has bounced more often. Against direct light and one bounce (0.0065 to 0.0082), A, eye only is at 0.6 to 0.9.
- At 3 to 6 m in the walk, both were wrong: the old reference was 2.6 to 3.7 times too bright, and the volume is too dark.

Earth is a special case. In the orbit cabin it is fully sunlit, 400 km straight below. The room's ceiling sees it through the windows over 0.3% of its hemisphere. With Earth the floor gets 0.65 to 0.82, about 40 times more. The eye does not see Earth, so no build has this light.

![Direct light of the engine, direct light of the tracer, indirect light of the tracer with Earth](pictures/path-traced.jpg)

The rows are the walk, the exit cabin and the orbit cabin. The indirect light has 256 paths per pixel.

Every number is in `path-traced-rows.txt`, also for wall and ceiling points. `seen-from-the-eye.txt` holds the table of seen lines, and `ceiling-levels.txt` the levels along one floor strip.

Limits:

- The tracer's direct light agrees with the engine's to about 6% in sum in the walk and the exit cabin. In the orbit cabin the sums differ by a factor of 2 (275 and 546). The pictures differ there only in a few pixels at the windows. This is not explained.
- `seen.py` weighs each surface by the light that it gets, without its paint.
- The wall points cover the walk and the orbit cabin. The selection found none in the exit cabin.
- The ceiling build was not filmed or timed against a budget. One take with 1024 lines per frame ended in a GPU reset, most likely caused by that take.

## What a pixel past the reach could read instead

This is an idea. It is not built or tested. Such a pixel could hold the volume's own light: read the volume's lobes with the pixel's normal at the place where the line from the eye to the pixel crosses the reach. The eye's map would take over only where the volume at that place is open to the outside.

- The light cannot step at the reach, because both sides read the same value there.
- By arithmetic from the light at 6 m on #191's branch, the exit cabin's floor past the reach would be 1.7 to 2.8 times the traced light, where it is now 12 to 54 times. The orbit cabin's floor would stay as even as it is inside the reach. The walk's floor would be too dark, at 0.05 to 0.26 of the traced light to 11 m.
- It would be wrong where a pixel past the reach stands in another room or behind a window, and the rule for "open to the outside" can make a new edge.

The volume's lost light in the walk is a separate fault. It deserves its own look first, because it limits every read past the reach.

## Terms

- The reach: pixels read the light volume to 6.5 m from the camera and fade out of it by 7.5 m. The volume's box ends at 9 m. Every distance is the Chebyshev distance, the largest of the three axes' distances.
- The base: #191's branch at 17fa3e53d. Past the reach, a pixel there reads the diffuse light of the environment map that was captured at the eye.
- The far store: a cube of the diffuse light that leaves the surfaces around the eye, 128 texels a side.
- The reference, in the first run ("the old reference" above): the far store captured again with the eye 0.1 m above a floor point, summed over the floor's hemisphere. It holds direct light and one bounce. Design A's own walk computes that bounce, so the reference is not fully independent of A. `reft2.py` also prints the ratio to the map captured there, which holds direct light alone.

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

A coarse texel would have to keep the light of surfaces at different distances apart. This was not built, because the ceiling fails in the orbit cabin without any coarse texel.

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
- Inside the reach in the walk, at 3 to 6 m, every build gives 0.01 to 0.07 of the old reference. The path tracer shows that both were wrong.
- The readout's steps are about 6% of the light.
- A thin bright line at the right edge of the straight halls is in every build, the base included. It sets their largest level to 255, so the table gives only the mean for the 16.6 m hall.
- The hand-off and the deck have no reference film, only the stills' floor rows.
- A takes the tracer's compute stage to 17 sampled images. The Vulkan specification guarantees 16.
- A leaves out the stars' mean light. The specular light is unchanged (#112).
- The renderer's full test suite was not run on the prototypes.

The scripts of #189 (`docs/research/issue-189/scripts`) give the stills and the walk. `scripts/` holds the rest, and `tools/` the tools that made the tables.
