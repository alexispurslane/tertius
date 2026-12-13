# #315: the probes' extra grain where planes meet

Since #292, the screen probes' light is grainier and flickers more on the boarding film's floor. #292's record measured grain 0.697 and flicker 2.497 against 0.676 and 2.405 on main 58eee5bde (`docs/research/issue-292/README.md`, "The boarding gate"). This record tests the hypothesis of #315's Diagnosis before any change.

All runs were on aleph (RX 9060 XT, RADV). The films come from `docs/research/issue-237/boarding.json` in the Release demo at 1920 × 1080. This pipeline reads lower absolute levels than #292's record (58eee5bde: grain 0.625, flicker 2.297 on the floor rows), so only rows of one pipeline compare.

## The hypothesis

Near a junction of two planes, the nearby probes cannot see some of the directions that a pixel reads. The known share (`screen_probe.glsl`) counts each probe only for the directions it knows, so fewer samples count there, and the pixel reads grainier.

## The kept share

The harmonics pass makes the probes' diffuse light from the raw rays of each probe and its neighbors, before the spatial filter runs. Each sample counts by its weight times its probe's known share of the cell. The kept share of a cell is the sum of those counted weights over the weight that all the cell's samples had before #292, when every sample counted in full:

kept = Σ weight · share / (own share · Σ weight)

where

- weight = a sample's weight by its distance from the probe's plane and by its tile.
- share = the sample's probe's share of the cell above that probe's plane (`shareAbove`).
- own share = this probe's own share of the cell above its plane.

On one plane every share equals the own share, so the kept share is 1. Where neighbors on another plane know less of the cell, it falls below 1.

[kept-share-view.patch](kept-share-view.patch) is a scratch change, not part of the engine. It makes the harmonics pass project the kept share of every cell in place of its light, and adds a probe view 3 to the composite that shows the probes' irradiance without the surface's color. A boarding take with `TERTIUS_PROBE_VIEW=3` and `--exposure -2` then films each pixel's kept share, as the integration reads it. [kept_share_bins.py](kept_share_bins.py) bins #292's extra grain and flicker per pixel by that film's mean luma. Its output is in [results/kept-share-bins.txt](results/kept-share-bins.txt).

## Result

Floor rows 0.6 to 1, frames 20 to 179, 58eee5bde against #292 (1b6a83776). The deciles run from the lowest kept share to full share:

| Kept-share decile | 1 | 2 | 3 | 4 | 5 | 6 | 7 | 8 | 9 | 10 |
|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| Extra grain, levels | 0.051 | 0.028 | 0.017 | 0.019 | 0.013 | 0.010 | 0.006 | 0.005 | 0.005 | 0.004 |
| Extra flicker, levels | 0.26 | 0.30 | 0.31 | 0.18 | 0.29 | 0.49 | 0.40 | 0.28 | 0.22 | 0.23 |

- **Grain: the hypothesis holds.** The extra grain falls steadily as the kept share rises, from 0.051 levels in the lowest decile to 0.004 at full share. The three lowest deciles, 30% of the floor's pixels, carry about 60% of the floor's extra grain of 0.016 levels.
- **Flicker: the hypothesis does not hold.** The extra flicker is spread over every decile, with no trend. Its cause lies elsewhere.

#292's bisection agrees on grain. With main's filter, harmonics and integration over #292's trace, which counts the untraced cells as dark at full weight, the grain stayed at 0.692 against 0.697. Counting the unknown cells does not help. Only samples that know those directions do.

![Top: the kept share, averaged over the walk, dark where it is low. Bottom: #292's extra grain, red where #292 is grainier](pictures/kept-share-over-grain-difference.png)

The map is averaged over a moving camera, so both pictures are blurred. The kept share falls most around the character, whose probes face every way, and in streaks where the floor meets other planes.

## The flicker's stage

Main a5278e5ef with one stage at a time put back to 58eee5bde. The harmonics pass and the filter changed only in #292, so they are 58eee5bde's files. The trace and the integration also changed in #296, so their variants reverse only #292's change to them (`git diff 58eee5bde 91d734bb1` for that file), and keep the pre-exposed light. Boarding floor, rows 0.6 to 1, frames 20 to 179. The raw output is in [results/stage-bisection.txt](results/stage-bisection.txt).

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

So one stage holds the flicker, and the same mechanism holds the grain: the harmonics pass divides each cell's sum by the known weight. Where few samples know a cell, the estimate rests on few rays. Which neighbors know the cell changes from frame to frame, because the probes move to new places every frame. Few samples give the grain, and the change from frame to frame gives the flicker. The time-averaged kept share hides those dips, which is why the flicker showed no trend in the deciles above.

## Three experiments that did not help

Each experiment is a scratch change to main a5278e5ef, filmed and measured as above. The raw output is in [results/experiments.txt](results/experiments.txt).

| Experiment | Change | Grain | Flicker |
|---|---|---:|---:|
| Main a5278e5ef | None | 0.641 | 2.398 |
| A. Rings | [experiments/a-rings.patch](experiments/a-rings.patch): the harmonics pass adds up to 2 more rings of neighbors until a cell's known weight reaches 0.9 of an open plane's | 0.640 | 2.371 |
| B. Concave fill | [experiments/b-concave-fill.patch](experiments/b-concave-fill.patch): a neighbor's cell below its plane counts as that neighbor's surface light, where the two probes meet in a concave junction | 0.640 | 2.394 |
| C. Same plane only | [experiments/c-same-plane.patch](experiments/c-same-plane.patch): the harmonics pass skips every neighbor whose normal differs from the probe's by more than about 8° | 0.647 | 2.380 |
| 58eee5bde, before #292 | None | 0.625 | 2.297 |

No experiment brings the grain or the flicker back to 58eee5bde's. A and B move each number by at most 0.027 flicker and 0.001 grain. C makes the grain worse, so the neighbors on other planes help more than they hurt.

58eee5bde's lower grain came at least partly from the light that #292 removed: the rays below the plane hit the probe's own surface, and that biased light was the same in every frame. Main has no such steady light to average in.

## The cut cells

The cut cells of a probe are the cells that its plane cuts, so that only part of each cell lies above the plane. The known share divides the few rays of such a cell by a small share, so these cells can hold the most noise.

[cut-cell-view.patch](cut-cell-view.patch) is a scratch change to main 5948bfa00. The harmonics pass projects 1 in each cut cell of the probe and 0 in all other cells, in place of the light. A boarding take with `TERTIUS_PROBE_VIEW=3` and `--exposure 0` then films how much each pixel's light comes from cut cells. [kept_share_bins.py](kept_share_bins.py) bins the extra grain and flicker per pixel by that film's mean luma. The raw output is in [results/cut-cell-bins.txt](results/cut-cell-bins.txt).

Floor rows 0.6 to 1, frames 20 to 179, 58eee5bde against main 5948bfa00. The deciles run from the least cut-cell light to the most:

| Cut-cell decile | 1 | 2 | 3 | 4 | 5 | 6 | 7 | 8 | 9 | 10 |
|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| Extra grain, levels | 0.000 | -0.003 | 0.017 | 0.010 | 0.005 | 0.005 | 0.010 | 0.063 | 0.041 | 0.069 |
| Extra flicker, levels | 0.01 | -0.02 | 1.07 | 0.65 | 0.35 | 0.24 | 0.31 | 0.13 | 0.10 | 0.16 |

- **Grain: mostly in the cut cells.** The three deciles with the most cut-cell light carry 0.173 of the 0.216 levels summed over all ten deciles. The correlation of cut-cell light with extra grain is 0.16. The top decile includes the character, whose probes face every way.
- **Flicker: not in the cut cells.** The largest extra flicker is in deciles 3 and 4, with little cut-cell light, and the correlation is -0.03. This agrees with the kept share: the flicker comes from which neighbors know a cell in each frame, not from the cut cells.

Main 5948bfa00 against #292 (1b6a83776) differs by at most 0.037 levels of grain in any decile. The merges since #292 did not change the probes' grain.

![Left: the cut-cell light, averaged over the walk. Right: main's extra grain over 58eee5bde, red where main is grainier](pictures/cut-cells-beside-grain-difference.png)

On a flat floor, the cut cells lie at the horizon, where the cosine weight is near 0, so the open floor is dark in the map. The map is brightest on the character and along the junctions, where a pixel reads probes of other planes.
