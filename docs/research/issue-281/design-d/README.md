# Design D, fallback A and D + A at roughness 0.2 (#281, research)

No Unreal Engine source was read for this work.

## The trees

| Tag | Branch and head | What it changes on research-281-with-300 (ef6b627b0) |
|---|---|---|
| B | the control, research-281-D~1 | nothing (the research dump and the pre-roll phases only) |
| D | research-281-D | the rays draw the 7.2° core at every roughness, and c = tan²θc / (α² + tan²θc) everywhere (0.91 at 0.2) |
| A | research-281-A | the rays draw the whole lobe below 0.25, and c follows main's ramp there: 1 to 0.15, 0 at 0.25 (0.5 at 0.2) |
| D + A | research-281-DA | D's core draw, and below 0.25 c is the smaller of the core's share and main's ramp (0.5 at 0.2) |

research-281-with-300 moved from e9966da38 to ef6b627b0 (HeldLength 2 to 1) while this ran. The control B reads as the
orchestrator's e9966da38 numbers did: walk shards 24/35/17, still shards 30/30/31, fringe mottle 0.0836/0.0862/0.0817.

## The bar at roughness 0.2, noise phases 0, 1 and 2

| Bar point | Bound | B (control) | D | A | D + A |
|---|---|---|---|---|---|
| 1. walk shards | at most 16 | 24/35/17 | 32/24/19, fail | 10/18/13, fail on phase 1 | 6/7/5 |
| 1. still shards | at most 16 | 30/30/31 | 6/9/9 | 2/4/1 | 3/6/1 |
| 1. fringe mottle | at most 0.0742 | 0.0836/0.0862/0.0817 | 0.0568/0.0523/0.0605 | 0.0343/0.0382/0.0387 | 0.0284/0.0325/0.0357 |
| 2. specks per walk frame (lamps + elsewhere) | main 1.2 + 0.4 | 9.0 + 1.4 | 1.2 + 0.0 | 0.5 + 0.1 | 0.1 + 0.0 |
| 2. foot grain per walk frame (band RMS) | main 0.0505 | 0.0640 | 0.0637, fail by eye | 0.0309 | 0.0331 |
| 3. side edge, rays' history, walk (test) | at least 10.1 px | 10.77 | 9.98 (1.62 px sharper) | 10.77 | 9.98 |
| 3. side edge, composite, walk / still | at least 10.1 px | 10.8 / 11.9 | 10.3 / 11.6 | 14.2 / 14.9 | 13.3 / 14.4 |
| 4. r20 rest (split.py walk - still) | at most 0.393 | 0.397/0.393/0.400 | 0.392/0.393/0.393 | 0.338/0.334/0.341 | 0.355/0.354/0.356 |

The path trace's side edge is 11.6 px. The test `ASmoothFloorsReflectionKeepsThePathTracesSideEdgeAndLampHalo` reads the
rays' history alone. Its comment says that at 0.2 the history holds no share of the probes' reflection, which holds
only while c is 1 below 0.25. The composite widths come from `pt268/measure.py` (the left edge) on the HDR frame 100.

Specks: isolated local maxima of the walked HDR frames 40 to 119 on the floor beside the door's reflection, above twice
the 9 x 9 median and twice the 21 x 21 median (scripts/specks.py). Foot grain per walk frame: RMS of luminance minus its
5 x 5 mean over the lower half of the door's reflected columns, over the band's mean (the same script).

## Where the bright ray samples come from (B, frames 40 to 119)

The tail split (scripts/tail-split.patch, scripts/tail.sh) keeps the same ray draws and zeroes the light of the rays
outside the 7.2° cap (core only) or inside it (tail only). The tail carries 9.6 % of the ray light on the floor.

| Light kept | specks: lamps | specks: elsewhere | foot grain |
|---|---|---|---|
| every ray (B) | 9.0 | 1.4 | 0.0640 |
| core only | 1.8 | 0.0 | 0.0713 |
| tail only | 14.4 | 1.1 | 0.0561 |

Every resolved sample brighter than the door's radiance (2.9) outside the lamps' boxes came from the tail: 184 of 184 on
the dark floor and 18 of 18 at the door's foot (out/tailsplit2.txt). So the specks around the lamps are tail hits. The
door's foot grain is not: the core alone grains more there, and D grains as much as B.

## 0.25 and 0.38

Every number at 0.25 and 0.38 is the same in B, D, A and D + A (out/r25-r38-*.txt). The tests' 0.25 is 64/255 = 0.251,
above the old exception. RoughReflectionEdgeTests at 0.25 fails in all four trees: contact 6.29 px against 5.94.
