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
