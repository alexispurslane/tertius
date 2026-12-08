# Cabin open share: the fix package on the CPU (PR #129, stage 1)

This study chose a fix package for the dark cabin floor of PR #129 on the CPU. It ran no GPU change. Three earlier research rounds on the PR found the causes (PR #129 comments 7496827767, 7497190942 and 7497752343).

## Terms

- **Open share:** the share of a surface point's cosine-weighted directions that leave the outer grid's box without a hit.
- **`d.a`:** the volume's estimate of the open share at a pixel (`applyLightVolumeSplit`). It gates the map's far light.
- **Truth:** the open share from a CPU ray count against the frame's 460,530 triangles.
- **Exact reader:** the reader's own model (`volumeSampleLobes`: corner cells and lobes) with no marks. Its lobes and corner visibility come from rays against the true triangles.
- **Blocked start:** a level of the reader whose start point lies inside marks, so that the level returns 0.
- **Leak pixel:** a pixel whose `d.a` is more than 0.1 above the exact reader's.

## Method

`tools/pipe.c` rebuilds the transmission chain of the volume from a mark rule, on the cabin frame of the earlier rounds (`demo-exit`, cabin camera, tick 399):

1. Marks per level, from the frame's triangles.
2. Each tap's pass: the share of 16 parallel rays between the two cell centers that cross no mark (the bundle of `volume_source.comp` and `volume_source_border.comp`).
3. The prep's weights without covers and `keep`: `fraction * pass * share`, and the hand-over weight `(1 - share) * pass`.
4. The sweep (32 directions) and the filter (6 lobes).
5. The reader and the level blend at each pixel.

With the GPU's own marks, the CPU's tap passes match the dumped passes to a mean error of 0.0006. The region values match the earlier CPU copy of the sweep without covers to 0.001. The covers and `keep` lower the floor by about 10% (0.034 against the GPU's 0.031).

## The parts

| Part | What it changes |
|---|---|
| (a) thin | Diamond support: plane half-width `0.5 * max(abs(n.x), abs(n.y), abs(n.z))` and matching edge tests (6-separating marks), 1 mm in front of the surface |
| (a) thin+halfback | The same marks, moved `0.5 * max(abs(n_i))` sub-voxels behind the surface, so that their centers lie behind it |
| (b) binary visibility | The reader tests the start and each corner path with a binary DDA (`gridSegmentClear`) instead of `segVisDirect` |
| (c1) step-out start | A blocked start moves out along the normal one sub-voxel at a time, up to 4 |
| (c2) finer-level start | The start and the corner paths use the finest grid that holds the start, with a binary march through the finest grid at each point |
| (d) taps rounded | A tap with pass >= 0.5 passes fully, below 0.5 not at all |
| (e) edge by rays | In the 1 m grid's hand-over layer, full sky only along a direction whose straight ray from the cell center reaches the box face |
| (f) 1/8 cell | Sub-voxels of 1/8 cell in the 1 m grid (an estimate only) |

## Results

Regions: 24 points each, the same points as the earlier rounds. Lobe measures: over every cell lobe whose exact value is below 0.9 (67,569 lobes). Frame measures: the whole frame at 480 × 270.

| Package | Floor in front | Left foot | Right foot | Left hull wall | Dark right wall | Lit right wall | Far ceiling | Lobe excess over exact | Lobes > exact + 0.1 | Up lobe under the roof (z 8.35 m) | Frame: starts blocked | Frame: leak pixels |
|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| truth | 0.070 | 0.090 | 0.082 | 0.217 | 0.101 | 0.148 | 0.214 | | | 0.256 (exact) | | |
| exact reader (no marks) | 0.063 | 0.061 | 0.055 | 0.185 | 0.090 | 0.121 | 0.492 | | | | 0.00% | 0.00% |
| today (GPU marks, CPU copy) | 0.034 | 0.013 | 0.007 | 0.099 | 0.030 | 0.074 | 0.488 | 0.0277 | 5147 | 0.663 | 2.20% | 0.01% |
| (a) thin | 0.046 | 0.019 | 0.012 | 0.119 | 0.043 | 0.086 | 0.566 | 0.0303 | 5424 | 0.671 | 0.19% | 1.89% |
| (a) thin+halfback | 0.039 | 0.022 | 0.014 | 0.111 | 0.040 | 0.070 | 0.488 | 0.0284 | 5260 | 0.627 | 0.51% | 0.10% |
| (d) thin+halfback, taps rounded | 0.048 | 0.034 | 0.024 | 0.128 | 0.054 | 0.081 | 0.490 | 0.0301 | 5467 | 0.578 | 0.51% | 0.13% |
| (e) thin+halfback, edge by rays | 0.039 | 0.021 | 0.014 | 0.110 | 0.039 | 0.061 | 0.483 | 0.0064 | 448 | 0.310 | 0.51% | 0.10% |
| **P = thin+halfback, rounded, edge by rays** | **0.048** | **0.033** | **0.024** | **0.127** | **0.052** | **0.072** | **0.485** | **0.0078** | **526** | **0.272** | **0.51%** | **0.13%** |
| P + (b) binary visibility | 0.046 | 0.029 | 0.019 | 0.126 | 0.051 | 0.071 | 0.461 | 0.0078 | 526 | 0.272 | 8.26% | 0.16% |
| P + (c1) step-out start | 0.048 | 0.033 | 0.024 | 0.127 | 0.052 | 0.072 | 0.485 | 0.0078 | 526 | 0.272 | 0.10% | 0.29% |
| P + (c2) finer-level start | 0.048 | 0.033 | 0.024 | 0.127 | 0.052 | 0.071 | 0.485 | 0.0078 | 526 | 0.272 | 0.44% | 0.04% |
| P + (c1) and (c2) | 0.048 | 0.033 | 0.024 | 0.127 | 0.052 | 0.071 | 0.485 | 0.0078 | 526 | 0.272 | 0.10% | 0.19% |
| P + plane samples rounded at 0.5 | 0.048 | 0.032 | 0.022 | 0.126 | 0.051 | 0.070 | 0.481 | 0.0078 | 526 | 0.272 | 0.51% | 0.06% |
| P with thin marks, (c1) and (c2) | 0.056 | 0.026 | 0.016 | 0.131 | 0.055 | 0.085 | 0.529 | 0.0116 | 903 | 0.338 | 0.01% | 1.23% |
| P + (f) 1/8-cell 1 m grid | 0.061 | 0.049 | 0.044 | 0.134 | 0.057 | 0.090 | 0.495 | 0.0097 | 794 | 0.327 | 0.14% | 0.20% |

The far ceiling's regional value is mostly the designed hand-over beyond the outer grid (second earlier round). Inside the grid's reach the region is not too bright.

## Pictures

`da-today-package-exact.png`: the per-pixel `d.a` of today (left), package P (middle) and the exact reader (right), at half resolution. The scale is logarithmic from 0.003 (black) to 1 (white).

![d.a: today, package P, exact reader](da-today-package-exact.png)

`da-marked-today-package-starts.png`: the same `d.a` for today, P, P with the step-out start (c1) and P with the finer-level start (c2). Blue marks a blocked start. Red marks a leak pixel.

![d.a with blocked starts and leak pixels](da-marked-today-package-starts.png)

## Findings

1. **Package P lifts the floors and the feet without the black saw-tooth.** Against today, the left foot rises from 0.013 to 0.033 and the right foot from 0.007 to 0.024. The floor in front rises from 0.034 to 0.048 and the dark right wall from 0.030 to 0.052. In the bottom third of the frame the blocked starts fall from 959 pixels to 11.
2. **Edge by rays removes most of the in-grid leak.** The lobes more than 0.1 above exact fall from 5,147 to 526. The up lobe under the roof falls from 0.663 to 0.272, against 0.256 exact.
3. **Thin+halfback beats thin.** Thin marks lift the floor in front more, but they let light through slanted panels: 1.9% leak pixels, and the far ceiling's inside rises above exact.
4. **Binary visibility (b) does not help.** With a binary start test, 8.3% of the frame starts blocked.
5. **Neither start design removes the remaining blocked starts without new light through a panel.** P's remaining blocked starts (0.51% of the frame) lie on the thin beams and rails under the ceiling. The step-out start (c1) brings them to 0.10%, but it doubles the leak pixels on one overhead panel (0.13% to 0.29%). The finer-level start (c2) has fewer leak pixels (0.04%), but it leaves 0.44% blocked and draws a saw-tooth band on the upper right wall. Its binary march through the finer grid causes the band.
6. **P has one real leak.** 172 pixels (0.13%) on the underside of the overhead panel at the upper left get `d.a` of about 0.24. A ray count at those pixels gives a median truth of 0.002. A traced pixel shows the cause: `segVisDirect` gives 0.27 visibility through the panel's thin marks to a corner cell outside the hull, whose lobes are open. Today's front-layer marks block that path. Rounding the plane samples at 0.5 halves the leak (0.06%), but it adds dark specks near the upper right wall.
7. **1/8 cell (f) lifts the feet most.** With P, the feet reach 0.049 and 0.044, near the exact reader's 0.061 and 0.055. The occupancy of the 1 m grid grows from 64 to 512 bits per cell (47 KB to 373 KB). The code cost is larger: the in-grid tap table (`volume_tap_lut.glsl`), the reader's bit reads (`occTrilinearDirect`, `occBilinearAxis`), the capture's 64-bit words and `volume_vis.comp` all assume 4 × 4 × 4 sub-voxels per cell. No GPU time was measured.

## Decision

The plan's stop rule applies: no package removed the blocked starts without new light through a wall. Stage 1 stops here, and the branch has no shader change.

## Reproduce

The inputs are the frame dump of the third round (`volume.bin`, `tris.bin`, `tags.bin`, `camera.txt`, `pixels.txt`) and the exact lobes (columns 25 to 30 of that round's `out-exact/cells.tsv`, as 14,024 × 6 doubles).

```bash
gcc -O3 -fopenmp -o pipe tools/pipe.c -lm
MARKS=halfback TAPS=round EDGE=rays FRAME=4 ./pipe volume.bin tris.bin tags.bin camera.txt pixels.txt exact_lobes.f64 runs/F_P
READER=exact MARKS=current FRAME=4 ./pipe volume.bin tris.bin tags.bin camera.txt pixels.txt exact_lobes.f64 runs/F_exact
python3 -I tools/table.py runs 'P=F_P'
python3 -I tools/panels.py runs out.png F_gpu F_P F_exact
python3 -I tools/leakmap.py runs out.png F_gpu F_P
```

`tools/pipe.c` lists every switch at its top. `START=s1` is the step-out start, `START=s2` the finer-level start, `VIS=bin` the binary visibility, `SUB2=8` the 1/8-cell grid and `PLANECUT=0.5` the rounded plane samples.
