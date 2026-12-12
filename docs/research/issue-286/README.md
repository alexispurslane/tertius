# Issue #286: the probes' reflection loses light under a uniform sky

Under a uniform sky, every direction brings the same light. So a white metal floor with a compensated albedo of 1 must reflect exactly the sky's light at every angle of view. On main, the screen probes' reflection of such a floor read 3 to 28% dark under a sky of 0.05 and up to 51% dark under a sky of 1. This record gives the two causes, the variants that were measured, the final design, its limits and the checks. All runs were on aleph (RX 9060 XT, RADV). The images repeat on one computer only, so another GPU or driver can read slightly different numbers.

## The test

`UniformSkyReflectionTests` renders a white metal floor under a uniform gray sky, with the eye pitched 15° down. It reads the floor's light in bands of 20 rows, from the horizon down to the bottom of the frame, as a share of the sky's light. Each band must read between 0.97 and 1.03 of the sky (SkyShare). The floor runs at roughness 0.25, 0.5 and 0.8, under skies of 0.05 and 1. A sky of 1 is above the level where the probes' sparkle weight acts, and a sky of 0.05 is below it.

![The floor under a sky of 1 at roughness 0.25: main on the left, #286 on the right](pictures/sky1-r64-main-left-fix-right.png)

The pictures map the sky's light to 0.7 on the display, so a floor at the sky's light has the sky's gray. On main the floor darkens toward the horizon.

## The two causes

1. **The sparkle weight.** The spatial filter weighs each sample of a cell by its sparkle weight (#258), so that a probe whose one ray met a small lamp does not spread that light over the probes around it. #258's weight was 1 / (1 + the sample's luminance at the frame's exposure). A guided ray takes the place of a cell's planned ray half of the time (`probe_guide.glsl`). So a cell that the guide seldom aims at holds nothing in one frame and about twice its light in the next, even where no lamp shines. Above display level 1, #258's weight gave the empty samples the most weight, and the mean fell. With guiding off, the difference between a sky of 0.05 and a sky of 1 went away.
2. **The horizon.** The reflection must count only the directions above the surface. A probe cell that the floor's plane cuts holds the light of its part above the plane and the floor's own light below it, which is dark on a metal. Near the horizon, the reflection's dominant direction grazes the floor and about half of its cells lie below the plane.

The worst band of each case, as a share of the sky's light:

| Variant | Sky 0.05, roughness 0.25 / 0.5 / 0.8 | Sky 1, roughness 0.25 / 0.5 / 0.8 |
|---|---|---|
| main d702b4210 | 0.724 / 0.893 / 0.927 | 0.495 / 0.632 / 0.875 |
| an early form of the horizon division, #258's weight | 0.955 / 0.958 / 0.983 | 0.652 / 0.688 / 0.931 |
| the room, no horizon division | 0.750 / 0.922 / 0.931 | 0.731 / 0.904 / 0.930 |
| the horizon division, no sparkle weight | 0.991 / 0.986 / 0.989 | 0.990 / 0.986 / 0.989 |
| #286 (the division and the room) | 0.985 / 0.982 / 0.989 | 0.972 / 0.973 / 0.988 |

So main's 0.49 under a sky of 1 had both causes. The division with #258's weight, and the room without the division, each leave the floor more than 3% dark. The division with no sparkle weight at all reads within 3%, but then the lamps' sparkles boil (below).

## The sparkle weight's room

A sample's weight now depends on its excess over the cell's room: 1 / (1 + the excess at the frame's exposure). The room is the smaller of:

- SparkleRoom (2) times the second brightest of the cell's samples,
- ProbeRoom (8) times the mean luminance of the probe's 64 cells.

A sparkle stands far above both and still counts about as much as a sample at 1 on the display. The guided rays' noise, from nothing to about twice the cell's light, stays inside the room where the bright directions cover at least a quarter of the probe's sphere. A sky over a floor covers half of it.

Each room alone failed one guard:

| Room | Failure |
|---|---|
| The second brightest alone, 2 times | A walked floor of roughness 0.38 grained at 0.0098, against 0.0062 on main (`GlossyFloorRenderTests`) |
| The probe's mean alone | A floor under a turning doorway and two lamps flickered at 0.0249, against 0.0209 on main (`ProbeHistoryRenderTests`). The doorway's light moves the probe's mean, and so the room of every cell |

The weight still matters. Without any sparkle weight on #286's head, a metal floor of roughness 0.38 under two lamps, with a block swinging behind the eye, boiled at 0.0716, and a walk over a floor of roughness 0.38 mottled at 0.0895. With the weight and its room, the two read 0.0145 and 0.0352. These are the runs `s-noweight` and `o-min28` in [results/variants.md](results/variants.md).

The probe's mean is summed in halves in shared memory, 6 steps over the 64 cells.

## The horizon division

The integration divides the read of the cells by the share of the cells' weights above the surface's geometric plane. A cell spans about CellAngle (0.443 rad), so its share above the plane grows from 0 to 1 as its middle rises from half of that angle below the plane to half of it above:

```glsl
float shareAbove(vec3 middle, vec3 n)
{ return clamp(0.5 + asin(clamp(dot(middle, n), -1.0, 1.0)) / CellAngle, 0.0, 1.0); }
```

where

- `middle` = the unit direction of the cell's middle, in world axes.
- `n` = the surface's unit geometric normal.
- `CellAngle` = the angle that one cell of the 8 × 8 equal-area octahedral map spans, 0.443 rad.

The harmonics' part divides by the share of its cosine lobe above the plane, (1 + cos θ) / 2, with θ the angle between the dominant direction and the normal. Both shares count at least LeastShareAbove, 0.5.

### The least share

A dominant direction that the geometric normal alone gives lies above the surface, so its share stays at about a half or more. A normal map can lean the shading normal, and so the dominant direction, below the surface's plane. Then the cells hold mostly the surface's own light, which on a non-metal is not dark (#292), and the division lifts it.

`ANonMetalFloorWithALeaningNormalMapReadsLittleBrighterThanAFlatOne` renders a white non-metal floor under a sky of 1, with a normal map that leans the normal 10° away from the eye. It compares each band with the same floor and a flat map:

| Least share | Band at the horizon, roughness 0.25: leaning map against flat map | Largest ratio of the leaning map's light to the flat map's |
|---|---|---:|
| main (no division) | | 1.05 |
| 0.05 | 4.71 against 1.49 times the sky | 3.16 |
| 0.5 (#286) | 1.46 against 1.49 times the sky | 1.20 (roughness 0.25, rows 190 to 209: 1.444 against 1.208) |

The test bounds the ratio's excess over 1 at 0.25 (LeaningExcess).

### A turned floor

The level floor's plane lies on map row borders, so every cell is wholly above or wholly below it. The review asked for a plane that cuts cells at a slant. The tests also turn the floor and the eye 20° about the eye's axis:

| Sky | Roughness 0.25 | 0.5 | 0.8 |
|---|---:|---:|---:|
| 0.05, turned 20° | 0.995 | 0.999 | 0.987 |
| 1, turned 20° | 0.896 | 0.963 | 0.986 |
| 1, turned 20°, main | 0.366 | 0.551 | 0.874 |

Under a sky of 0.05 the turned floor reads within 3%. Under a sky of 1 it loses up to 10%. The cut cells hold the sky's light and the dark floor's in one cell, so their samples range wider than the guided rays' noise, and the sparkle room takes part of the light. #298 tracks this with the case of a small bright opening, where ProbeRoom falls under the opening's own light. `AWhiteMetalFloorTurnedUnderABrightUniformSkyLosesLittleOfItsLight` bounds the loss at 12% (TurnedBrightSkyLoss).

## The margin

The worst band of the level floor reads 0.972, at sky 1 and roughness 0.25, the band just below the horizon. The bound is 0.97. Without any sparkle weight, the same band reads 0.990 under both skies. So the division's linear model of the cut cells leaves about 1%, and the sparkle room takes about 1.8% more under a sky of 1, the same cause as the turned floor's loss (#298). Under a sky of 0.05 the band reads 0.985. A different GPU can read a little lower, since the images repeat on one computer only. The issue's acceptance is 3%, so the test keeps 0.97.

## The lamp scenes

The room lowered the lamp scene's still flicker from 0.0156 to 0.0141, and the turning flicker stayed near main's (0.0213 against 0.0209, 0.0236 against 0.0229). The bound is a share of the still view, so the lamp tests' shares rose from 1.34 and 1.47 to 1.51 and 1.67. The three lamp tests now have their own bound, LampCalmShare 1.75. The test without lamps keeps CalmShare 1.5.

To check that 1.75 still catches the fault that these tests guard, #277's fault, the follow ramp to 0.4 instead of 0.6, was put back on #286's head. It flickered at 0.0741 at 2.5 times the deck's rate, 5.3 times the still view.

## The probe tests on the final head

| Measure (`GlossyFloorRenderTests`, `ProbeHistoryRenderTests`) | main | #286 |
|---|---:|---:|
| Walked grain at roughness 0.38 | 0.0062 | 0.0068 |
| Walked grain at roughness 0.6 | 0.0079 | 0.0074 |
| Walked mottle at roughness 0.38 | 0.0368 | 0.0351 |
| Walked mottle at roughness 0.6 | 0.0562 | 0.0485 |
| Swinging block's boil, metal 0.38 | 0.0146 | 0.0145 |
| Change across the tiles' edges, matte / metal 0.38 | 0.864 / 0.977 | 0.863 / 0.988 |
| Hold lag at roughness 0.38 | 0.55 frames | 0.51 frames |

The walked grain at roughness 0.38 rose by 10%. The grain at 0.6 and both mottles fell. The grain at 0.38 moves a lot between variants, from 0.0035 to 0.0105 ([results/variants.md](results/variants.md)), and no single change explains the rise. Without any sparkle weight it read 0.0063, so the room and the division together give the 0.0068. The films below show whether the rise is visible on the boarding floor.

## The films

The takes ran on the merged head against main 2d751915c, each tree built in Release.

- The deck: `scripts/temporal-upscale-timing.json` at 1920 × 1080 and a fixed exposure of −0.04 stops, 120 frames.
- The boarding: `docs/research/issue-237/boarding.json`, 180 frames at a fixed exposure of −5.043 stops.
- The orbit ceiling: `docs/research/issue-243/scripts/rect-lamps-long.json`, 1200 frames at −2.389 stops, measured by #219's 7-window boil (`boil_windows.py`).

![The deck, frame 90: main on the left, #286 on the right](pictures/deck-frame90-main-left-fix-right.jpg)

![The boarding, frame 120: main on the left, #286 on the right](pictures/boarding-frame120-main-left-fix-right.jpg)

The videos play at game speed, main on the left and #286 on the right:

- [videos/deck-main-left-fix-right.mp4](videos/deck-main-left-fix-right.mp4): the whole deck at half size.
- [videos/deck-floor-main-left-fix-right.mp4](videos/deck-floor-main-left-fix-right.mp4): the deck floor's lower left quarter at full size.
- [videos/boarding-main-left-fix-right.mp4](videos/boarding-main-left-fix-right.mp4): the whole boarding at half size.

[film_lg.py](film_lg.py) measures a region of each film from frame 20, in levels of 8-bit luma. The level is the region's mean. The grain is the mean distance of each pixel from its 5 × 5 box mean, as a share of the level. The flicker is #279's measure, the root mean square of each 15 × 15 block mean's second difference over frames, over √6, as a share of the level ([results/films.txt](results/films.txt)).

| Region | Level, main → #286 | Grain, main → #286 | Flicker, main → #286 |
|---|---|---|---|
| Deck floor, lower left quarter | 212.4 → 223.7 | 0.0035 → 0.0028 | 0.00018 → 0.00012 |
| Deck, whole frame | 211.2 → 218.5 | 0.0051 → 0.0045 | 0.00027 → 0.00024 |
| Boarding floor, lower 40% | 73.1 → 74.5 | 0.0091 → 0.0090 | 0.0330 → 0.0323 |
| Boarding, whole frame | 112.4 → 113.5 | 0.0106 → 0.0105 | 0.0534 → 0.0527 |

The grain and the flicker fall on both floors. The deck floor's level rises by 5%, because its reflection of the bright deck no longer loses light near the horizon. That rise is the fix, not a new fault: a white floor under a bright surround must reflect the surround's light. The boarding floor's level rises by 2%. The boarding's flicker measure is high in both trees because the eye walks, and the measure keeps the true motion.

| Orbit ceiling, 7-window boil | main | #286 |
|---|---:|---:|
| Mean ± standard error | 0.454 ± 0.008 | 0.441 ± 0.008 |

The boil stays under 0.50 ([results/boil-main.txt](results/boil-main.txt), [results/boil-fix.txt](results/boil-fix.txt)).

The level floor under the uniform sky, main on the left and #286 on the right, at roughness 0.5 under a sky of 1 and at roughness 0.25 under a sky of 0.05:

![Sky 1, roughness 0.5](pictures/sky1-r128-main-left-fix-right.png)

![Sky 0.05, roughness 0.25](pictures/sky0.05-r64-main-left-fix-right.png)

## Cost

The deck's interleaved A/B ran 6 runs of each tree, main 2d751915c against the merged head, at 1920 × 1080 with the dynamic render scale ([results/ab-6runs.txt](results/ab-6runs.txt)). The script logged the GPU's clocks every 0.5 s ([results/ab-clocks.csv](results/ab-clocks.csv)).

| Tree | Median GPU frame span | Runs, ms |
|---|---:|---|
| main | 8.389 ms | 8.455, 8.373, 8.372, 8.447, 8.362, 8.406 |
| #286 | 8.451 ms | 8.447, 8.419, 8.454, 11.471, 8.463, 8.432 |

The memory clock stayed at 1258 MHz in every busy sample of every run except one: in #286's run 4, the shader clock fell from about 3.1 GHz to between 1.7 and 2.1 GHz, and one sample read a memory clock of 875 MHz. That run took 11.471 ms. The median leaves it out. The other runs overlap with main's, and #286 costs about 0.06 ms: the probes' integration takes 0.022 ms more (the division's shares) and the filter 0.015 ms more (the probe's mean). The deck stays under 8.6 ms.

## Follow-up

- #298: the sparkle room takes light from cells that a surface cuts and from small bright openings.
- #292: a probe's rays below its surface bring the surface's own light into its cells.
