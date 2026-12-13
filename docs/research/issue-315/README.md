# #315: the probes' extra grain where planes meet

Since #292, the screen probes' light is grainier and flickers more on the boarding film's floor. #292's record measured grain 0.697 and flicker 2.497 against 0.676 and 2.405 on main 58eee5bde (`docs/research/issue-292/README.md`, "The boarding gate"). This record tests the hypothesis of #315's Diagnosis and finds where the extra grain and flicker come from.

## Decision

#315 closes with no change to the engine. On main 5948bfa00 the boarding floor reads grain 0.646 and flicker 2.379, against 0.625 and 2.297 on 58eee5bde. That is 3.4% more grain and 3.6% more flicker. A side-by-side film of the walk at game speed (not kept in the repository, because of its size) and a crop of the worst wall foot show no difference that a viewer can see. #292 removed a bias, the light of the probe's own surface below its plane, and the remaining gap is the noise that its removal leaves.

![The wall foot at frame 150, 2× nearest. Left: 58eee5bde. Right: main 5948bfa00](pictures/wall-foot-frame-150-58eee5bde-beside-main.png)

All runs were on aleph (RX 9060 XT, RADV). The films come from `docs/research/issue-237/boarding.json` in the Release demo at 1920 × 1080. The measures are #292's (`docs/research/issue-292/README.md`), in 8-bit luma levels:

- grain = the mean of |luma − its 5 × 5 box mean|.
- flicker = the root mean square of each 15 × 15 block's second difference over frames, over √6.
- floor rows = the bottom 40% of the image (rows 0.6 to 1 of its height), frames 20 to 179.

This record's films and encoder read lower absolute levels than #292's record (58eee5bde: grain 0.625, flicker 2.297 on the floor rows). So only numbers inside this record compare. #292 (1b6a83776) reads grain 0.641 and flicker 2.379 here.

## The hypothesis

Near a junction of two planes, the nearby probes cannot see some of the directions that a pixel reads. The known share (`screen_probe.glsl`) counts each probe only for the directions it knows, so fewer samples count there, and the pixel reads grainier.

## The kept share

Each screen probe traces 64 rays, one in each cell of an 8 × 8 octahedral map of directions. The harmonics pass makes the probes' diffuse light from the raw rays of each probe and its neighbors, before the spatial filter runs. Each sample counts by its weight times its probe's known share of the cell. The known weight of a cell is the sum of those counted weights. The kept share of a cell is its known weight over the weight that all the cell's samples had before #292, when every sample counted in full, and over this probe's own share:

kept = Σ weight · share / (own share · Σ weight)

where

- weight = a sample's weight by its distance from the probe's plane and by its tile.
- share = the sample's probe's share of the cell above that probe's plane (`shareAbove`).
- own share = this probe's own share of the cell above its plane.

On one plane every share equals the own share, so the kept share is 1. Where neighbors on another plane know less of the cell, it falls below 1.

A scratch change, not kept in the repository, makes the harmonics pass project the kept share of every cell in place of its light, and adds a probe view 3 to the composite that shows the probes' irradiance without the surface's color. A boarding take with `TERTIUS_PROBE_VIEW=3` and `--exposure -2` then films each pixel's kept share, as the integration reads it. A short script binned #292's extra grain and flicker per pixel by that film's mean luma. Per pixel, grain is the mean over frames of |luma − its 5 × 5 box mean|, and flicker is the mean over frames of |luma(t) − 2 luma(t − 1) + luma(t − 2)|. The per-pixel flicker is not the film's block flicker, so its decile values are about 3 to 4 times larger than the film's flicker difference. Compare the flicker deciles only with each other.

## Result

The table compares #292 (1b6a83776) with 58eee5bde on the floor rows. The deciles run from the lowest kept share to full share:

| Kept-share decile | 1 | 2 | 3 | 4 | 5 | 6 | 7 | 8 | 9 | 10 |
|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| Extra grain, levels | 0.051 | 0.028 | 0.017 | 0.019 | 0.013 | 0.010 | 0.006 | 0.005 | 0.005 | 0.004 |
| Extra flicker, levels | 0.26 | 0.30 | 0.31 | 0.18 | 0.29 | 0.49 | 0.40 | 0.28 | 0.22 | 0.23 |

- **Grain: the hypothesis holds.** The extra grain falls overall as the kept share rises, from 0.051 levels in the lowest decile to 0.004 at full share. The three lowest deciles, 30% of the floor's pixels, carry about 60% of the floor's extra grain of 0.016 levels.
- **Flicker: the hypothesis does not hold.** The extra flicker is spread over every decile, with no trend. Its cause lies elsewhere.

#292's bisection agrees on grain. With main's filter, harmonics and integration over #292's trace, which counts the untraced cells as dark at full weight, the grain stayed at 0.692 against 0.697. Counting the unknown cells does not help. Only samples that know those directions do.

![Top: the kept share, averaged over the walk, dark where it is low. Bottom: #292's extra grain, red where #292 is grainier, blue where it is smoother](pictures/kept-share-over-grain-difference.png)

The map is averaged over a moving camera, so both pictures are blurred. The kept share falls most around the character, whose probes face every way, and in streaks where the floor meets other planes.

## The flicker's stage

Each variant puts one stage of main a5278e5ef back to 58eee5bde. The harmonics pass and the filter changed only in #292, so they are 58eee5bde's files. The trace and the integration also changed in #296, so their variants reverse only #292's change to them (`git diff 58eee5bde 91d734bb1` for that file), and keep the pre-exposed light. The table gives the floor rows.

| Tree | Grain | Flicker |
|---|---:|---:|
| 58eee5bde, before #292 | 0.625 | 2.297 |
| Main a5278e5ef | 0.641 | 2.398 |
| Main with 58eee5bde's trace | 0.639 | 2.434 |
| Main with 58eee5bde's harmonics | 0.638 | 2.318 |
| Main with 58eee5bde's filter | 0.640 | 2.385 |
| Main with 58eee5bde's integration | 0.639 | 2.510 |

- **Flicker: the harmonics pass.** Without its known share, the flicker falls to within 0.021 of 58eee5bde's. The other stages leave it or raise it. #292's own bisection found the same (2.414 against 2.405).
- **Grain: no single stage.** Each variant leaves the grain within 0.003 of main's. In #292's bisection, the grain came back only when the trace traced every ray below the plane and the reads counted every probe in full.

So the flicker sits in one stage, the harmonics pass's known share. The grain needs the trace and the reads together. A hypothesis, not measured here, explains the flicker: the harmonics pass divides each cell's sum by its known weight, and which neighbors know the cell changes from frame to frame, because the probes move to new places every frame. A time-averaged kept share would hide such dips, which would explain why the flicker showed no trend in the deciles above.

## Three experiments that did not help

Each experiment is a scratch change to main a5278e5ef, filmed and measured as above.

| Experiment | Change | Grain | Flicker |
|---|---|---:|---:|
| Main a5278e5ef | None | 0.641 | 2.398 |
| A. Rings | The harmonics pass adds up to 2 more rings of neighbors until a cell's known weight reaches 0.9 of an open plane's | 0.640 | 2.371 |
| B. Concave fill | A neighbor's cell below its plane counts as that neighbor's surface light, where the two probes meet in a concave junction | 0.640 | 2.394 |
| C. Same plane only | The harmonics pass skips every neighbor whose normal differs from the probe's by more than about 8° | 0.647 | 2.380 |
| 58eee5bde, before #292 | None | 0.625 | 2.297 |

No experiment brings the grain or the flicker back to 58eee5bde's. A and B move each number by at most 0.027 flicker and 0.001 grain. C makes the grain worse, so the neighbors on other planes help more than they hurt.

This record does not measure why 58eee5bde's grain is lower. #292's bisection shows only this: the grain came back to 58eee5bde's level when the trace traced every ray below the plane and the reads counted every probe in full.

## The cut cells

The cut cells of a probe are the cells that its plane cuts, so that only part of each cell lies above the plane. The known share divides the few rays of such a cell by a small share, so these cells can hold the most noise.

A scratch change to main 5948bfa00 makes the harmonics pass project 1 in each cut cell of the probe and 0 in all other cells, in place of the light. A boarding take with that change, `TERTIUS_PROBE_VIEW=3` and `--exposure 0` then films how much each pixel's light comes from cut cells. The same script binned the extra grain and flicker per pixel by that film's mean luma.

The table compares main 5948bfa00 with 58eee5bde on the floor rows. The deciles run from the least cut-cell light to the most:

| Cut-cell decile | 1 | 2 | 3 | 4 | 5 | 6 | 7 | 8 | 9 | 10 |
|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| Extra grain, levels | 0.000 | -0.003 | 0.017 | 0.010 | 0.005 | 0.005 | 0.010 | 0.063 | 0.041 | 0.069 |
| Extra flicker, levels | 0.01 | -0.02 | 1.07 | 0.65 | 0.35 | 0.24 | 0.31 | 0.13 | 0.10 | 0.16 |

- **Grain: mostly in the cut cells.** The three deciles with the most cut-cell light carry 0.173 of the 0.216 levels summed over all ten deciles. The correlation of cut-cell light with extra grain is 0.16. The top decile includes the character, whose probes face every way.
- **Flicker: not in the cut cells.** The largest extra flicker is in deciles 3 and 4, with little cut-cell light, and the correlation is -0.03. This agrees with the kept share, where the flicker also showed no trend.

Main 5948bfa00 reads 0.005 levels more grain than #292 (1b6a83776) and the same flicker, 2.379. Most of the extra grain over 58eee5bde, 0.016 of 0.021 levels, came with #292. Per decile, main and #292 differ by up to 0.037 levels of grain.

![Left: the cut-cell light, averaged over the walk. Right: main's extra grain over 58eee5bde, red where main is grainier, blue where it is smoother](pictures/cut-cells-beside-grain-difference.png)

On a flat floor, the cut cells lie at the horizon, where the cosine weight is near 0, so the open floor is dark in the map. The map is brightest on the character and along the junctions, where a pixel reads probes of other planes.
