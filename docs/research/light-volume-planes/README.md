# Planes per cell in the light volume: the CPU prototype (issue #146)

This study settles the open forks of issue #146 on the CPU, on the cabin frame of PR #129. Each cell of the light volume keeps a few planes in place of its solid 4 × 4 × 4 sub-voxel marks. Nothing ran on the GPU, and no shader changed. The design itself is in the wiki: [Walls in the light volume, "Planes per cell"](https://github.com/alexispurslane/tertius/wiki/light-volume-walls#planes-per-cell-146).

## Answer

With the settled planes, the cabin's per-pixel open share has:

- no black saw-tooth at the wall feet: a thin dark crease line remains, in the same place as the exact reader's;
- no light through the overhead panels or the roof: 12 pixels (0.009%) are more than 0.1 above both the exact reader and the ray count, and at each of them the exact reader is also more than 0.1 above the ray count;
- no blocked starts, and dark specks at the exact reader's level (188 against 185).

The settled planes are:

| Fork | Choice | Measured reason (real leak pixels unless stated) |
|---|---|---|
| Grouping | 6 signed facings × 3 height bins = 18 fixed bins per cell, summed with atomics, no sort | 1 bin per facing: 49. 3 bins: 12 |
| K | 6 planes per cell, the largest bins by area | K = 2: 245. K = 3: 105. K = 4: 16. K = 6: 12 |
| Mask | 4 × 4, conservative | Point samples at the column centers: 253. 8 × 8: 15, with 4 times the capture's columns |
| Past the K-th plane | Drop the smallest bins | Merge into the nearest kept plane at K = 4: 329, drop: 85 (reader only, before the margin) |
| Seams | A cell's planes also block 1/8 cell past its faces | No margin: 61 (at K = 8). 1/8 cell: 12. 1/4 cell: 12 |
| Sides | A plane blocks both ways | One-sided planes: 22,849 (before the other fixes) |
| Tap check | The line between the two cell centers, binary | The 16-ray bundle rounded at 0.5: 272. Half as wide: 71. Rounded at 0.75: 12, but the feet fall to 0.024 and 0.022 |
| Reader | The level's own planes on the straight line to each front corner, binary | The finest level's planes: the same 12, and the same picture |
| Reader start | 0.25 cell off the surface, as the exact reader | A 2 cm start: 2.2% of the frame with every corner closed, and 435 dark specks against 237 |
| Face visibility | One line from the face's place, 0.02 cell off it, the face's own plane excluded | Wrongly closed neighbor centers: 11 to 12% against today's 24 to 31% |

## Terms

- **Open share (`d.a`):** the volume's estimate, at one pixel, of the share of the surface point's cosine-weighted directions that leave the outer grid's box without a hit. It gates the environment map's far light.
- **Ray count (truth):** the open share from 1,024 cosine rays per pixel against the frame's 460,530 triangles.
- **Exact reader:** the reader's own model (`volumeSampleLobes`: eight corner cells and their lobes) with no marks. Its corner visibility and its lobes come from rays against the true triangles.
- **Leak pixel:** a pixel whose `d.a` is more than 0.1 above the exact reader's. **Real leak pixel:** also more than 0.1 above the ray count.
- **All corners closed:** a level with weight above 0.05 whose front corners all get visibility 0, so that the level reads 0.
- **Dark speck:** a pixel more than 0.05 below the median of its 3 × 3 neighbors.
- **Bin:** the sums that one group of samples adds in one cell: area, area × normal and area × place, plus the mask.
- **Plane:** a unit normal n, an offset d (the plane is n · x = d), the axis of its bin (the triangles' largest normal axis) and a mask of 4 × 4 columns over the cell's face across that axis. A set bit says that the surface exists in that column of the cell.
- **Real leak pixels** in the tables come from the whole frame at 480 × 270 (129,600 pixels).

## The model on the CPU

`tools/planes.c` is the CPU copy of the light volume of `docs/research/cabin-open-share-fix/tools/pipe.c`, with the gates of #142, plus `MARKS=planes`. It runs the whole chain: the planes, the tap passes, the sweep's weights without covers, the sweep (32 directions), the filter (6 lobes), the reader and the level blend. Without `MARKS=planes` it is the #142 tool.

1. **Capture.** Each triangle samples the columns of a level at 4 per cell side along its largest normal axis, as the paint capture does. A column center inside the triangle adds its area, area × normal and area × place to one bin of the cell that holds the sample. The bin is the triangle's signed facing and the third of the cell, along that axis, where the triangle's plane crosses the cell's middle line. Every column that the triangle overlaps sets its mask bit in every cell along the axis that the surface's piece in that column reaches. A cell that gets only mask bits from a triangle also gets that triangle's plane at a weight of 1/256 of a sample, so that the bit has a plane.
2. **Reduce.** Each cell keeps the 6 bins of largest area, ties to the lower bin index, and drops the rest. A kept bin's plane has the normalized summed normal and passes through the area-weighted mean place.
3. **Test.** A segment is blocked when it crosses a plane of a cell it passes through, inside that cell's box grown by 1/8 cell on each side, at a column whose mask bit is set. The tap check, the outer grid's edge by rays, the face visibility and the reader all use this one test.

## Results

Regions: 24 points each, the points of the earlier rounds. Frame: the whole cabin frame at 480 × 270.

| Variant | Floor in front | Left foot | Right foot | Left hull wall | Dark right wall | Lit right wall | Far ceiling | Leak px | Real leak px | Blocked starts | All corners closed | Specks | Dark specks |
|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| ray count | 0.070 | 0.090 | 0.082 | 0.217 | 0.101 | 0.148 | 0.214 | | | | | | |
| exact reader | 0.063 | 0.061 | 0.055 | 0.185 | 0.090 | 0.121 | 0.492 | 0 | 0 | 0.00% | 0.00% | 546 | 185 |
| today's marks (9c59b7279) | 0.034 | 0.013 | 0.007 | 0.099 | 0.030 | 0.074 | 0.488 | 19 | 19 | 2.20% | 0.00% | 473 | 155 |
| P with the gate (branch head) | 0.048 | 0.033 | 0.023 | 0.127 | 0.052 | 0.070 | 0.477 | 95 | 42 | 0.51% | 1.28% | 423 | 133 |
| **planes** | **0.055** | **0.032** | **0.033** | **0.120** | **0.040** | **0.077** | **0.487** | **12** | **12** | **0.00%** | **0.44%** | **525** | **188** |
| planes, lobes from rays | 0.062 | 0.064 | 0.055 | 0.186 | 0.091 | 0.117 | 0.492 | 13 | 12 | 0.00% | 0.44% | 585 | 246 |

The last row reads the exact lobes through the planes. It separates the reader from the sweep: the planes' reader is within 0.004 of the exact reader in every region. What the planes lose against it, for example 0.040 against 0.091 on the dark right wall, the sweep loses (below, "What planes do not fix").

Lobe measures, over every cell lobe whose exact value is below 0.9 (67,569 lobes): mean excess over exact, and lobes more than 0.1 above exact.

| Variant | Excess | Lobes > exact + 0.1 | Up lobe under the roof (z 8.35 m) |
|---|---:|---:|---:|
| exact | | | 0.256 |
| today's marks | 0.0277 | 5,147 | 0.663 |
| P with the gate | 0.0078 | 526 | 0.272 |
| planes | 0.0082 | 637 | 0.315 |

## Pictures

The scale is logarithmic from 0.003 (black) to 1 (white). In the marked pictures, red is a real leak pixel, orange a leak pixel against the exact reader only, blue a blocked start, yellow a level with all its front corners closed, and magenta a dark speck. The ray count and the exact reader are never marked.

`pictures/open-share-plain.png`: the ray count, the exact reader and today's marks (top), P with the gate and the planes (bottom).

![open share, plain](pictures/open-share-plain.png)

`pictures/open-share-marked.png`: the same, marked.

![open share, marked](pictures/open-share-marked.png)

`pictures/wall-foot-left.png` and `pictures/wall-foot-right.png`: the wall feet at 3 × zoom, unmarked, in the same order. Today's marks draw the saw-tooth. The planes draw the exact reader's thin crease line.

![left wall foot](pictures/wall-foot-left.png)

![right wall foot](pictures/wall-foot-right.png)

`pictures/overhead-panels.png`: the overhead panels at 3 × zoom, the last three marked. P's red leak on the left panel's underside is gone.

![overhead panels](pictures/overhead-panels.png)

`pictures/forks.png`: one fork changed at a time from the planes, marked: point-sampled masks, one bin per facing, no seam margin, the 16-ray tap bundle (top); K = 3 and the planes (bottom).

![forks](pictures/forks.png)

## How each fork was settled

### Masks: conservative

Point-sampled masks leave holes where a slanted surface's column center falls into the next cell along the axis. The surface still crosses the first cell there, but that cell's mask bit is clear. A trace of one leak pixel on the left overhead panel found exactly this. Conservative masks set the bit in every cell that the surface's piece in the column reaches, and in every column that the triangle only partly covers. Real leak pixels fall from 253 to 12 (all else final).

8 × 8 masks give a little more light (feet 0.038 and 0.040, dark right wall 0.046) and fewer dark specks (139), with 15 real leak pixels against 12. The capture would visit 4 times the columns of today's paint, so 4 × 4 stays. 8 × 8 is the first option to try if a scene needs it.

### Grouping: 18 fixed bins

A bin per signed facing alone averages two same-facing surfaces of one cell into a plane between them. A traced pixel at the top of the frame showed a wall and a panel 36 cm in front of it in one 1 m cell. Their mean plane lay between the reader's start and the panel, so the segment crossed no plane. Three height bins per facing separate such surfaces: 49 real leak pixels with one bin, 49 with two and 12 with three. The bins are fixed, so the sums are integer atomic adds into known addresses. A slot claimed by an atomic compare-and-swap would make the kept planes depend on the order of the atomics and break determinism on one machine.

Cells by the number of bins in use (three bins per facing), with the samples:

| Grid | Cells with surface | With more than 4 bins | With more than 6 bins | Area past K = 4 | Area past K = 6 |
|---|---:|---:|---:|---:|---:|
| 0.25 m | 981 | 134 | 60 | 3.3% | 0.7% |
| 0.5 m | 848 | 140 | 61 | 3.7% | 0.9% |
| 1 m | 916 | 222 | 113 | 3.5% | 1.0% |

### K and the planes past it

K = 6 keeps 99% of the area. K = 4 has 16 real leak pixels and 46 leak pixels against the exact reader, against 12 and 12. The dropped bins are the smallest. Merging them into the kept plane of the nearest normal tilts that plane: at K = 4, before the margin, the reader alone had 329 real leak pixels with the merge and 85 with the drop. A partial block (an opacity per cell for the dropped area) would bring back the blur of the marks, so it was not tried.

### Seams: a margin of 1/8 cell

Each cell's planes are fitted alone, so two neighbor cells' pieces of one folded panel do not meet at their shared face. A traced pixel showed a segment that crossed the true panel near a cell's edge, while the cell's fitted plane, tilted 16° by the fold, crossed the segment in the next cell. Letting each cell's planes block up to 1/8 cell past its faces closes these cracks: 61 real leak pixels without the margin, 12 with 1/8 or 1/4 cell.

### Sides: both ways

A plane that blocks only a segment that enters it from its front gave 22,849 real leak pixels. The cabin has surfaces that are captured from one side only, and the triangles' winding is not a reliable outside.

### The tap check: the line between the centers

The 16-ray bundle, one sub-voxel wide and rounded at 0.5, passes a tap fully when a panel's edge crosses half of the bundle. With marks, the panels were about a sub-voxel larger, so more of the bundle's rays were blocked. A trace of the sweep from a cell under the left overhead panel found two such taps in the 1 m grid: they passed although the line between the two centers hit the panel. Results with the planes:

| Tap rule | Floor in front | Left foot | Right foot | Dark right wall | Real leak px |
|---|---:|---:|---:|---:|---:|
| 16 rays, rounded at 0.5 | 0.079 | 0.053 | 0.046 | 0.052 | 272 |
| 16 rays half as wide, rounded at 0.5 | 0.077 | 0.049 | 0.042 | 0.048 | 71 |
| 16 rays, rounded at 0.75 | 0.035 | 0.024 | 0.022 | 0.031 | 12 |
| the line between the centers | 0.055 | 0.032 | 0.033 | 0.040 | 12 |

The line is the reader's own visibility model, and it costs one segment per tap. Against 16 rays on the true triangles (the share rounded at 0.5), the planes' line passes through a surface on 0.03%, 0.03% and 0.50% of the in-grid taps of the 0.25, 0.5 and 1 m grids. Today's marks pass on 0%, 0% and 0.39%, and P's on 1.20%, 0.21% and 0.59%. The line is blocked in the open on 1.69%, 1.58% and 1.09%, today's marks on 2.62%, 2.79% and 1.40%, and P's on 3.19%, 3.38% and 1.94%.

### The reader

The reader tests the straight line from its start to each front corner's center against the planes of its own level, and a corner is open or closed. There is no start test, because a plane has no inside, and no `endOcc`, because a corner center inside a solid lies behind that solid's front plane. Reading the finest level's planes along the line changed nothing that matters (12 real leak pixels, 177 dark specks against 188), so the reader keeps one level.

The reader still needs its start offset of 0.25 cell. A fitted plane can lie a few centimeters off its own surface: a curved hull in a 1 m cell, or two facets in one bin. A 2 cm start then crosses its own surface's plane. With two height bins, a 2 cm start had 2.21% of the frame with all corners closed and 435 dark specks, against 0.33% and 237 at 0.25 cell.

### Face visibility

A cell face sends its light to the 27 neighbor centers that it sees. With planes, the face tests one line from its place, 0.02 cell off it along its normal, and its own plane does not count. Against rays from the same start on the true triangles, over every face with at least half a column of area:

| Grid | Faces | Neighbor centers | Planes: closed but open | Planes: open but hit | Today's sweep marks: closed but open | Today's sweep marks: open but hit |
|---|---:|---:|---:|---:|---:|---:|
| 0.25 m | 2,047 | 26,764 | 12.0% | 0.7% | 23.9% | 2.1% |
| 0.5 m | 2,048 | 26,717 | 11.7% | 1.9% | 30.7% | 1.9% |
| 1 m | 2,277 | 29,373 | 10.7% | 3.3% | 24.6% | 4.5% |

The marks' column runs `volume_vis.comp`'s rule (three starts and the walk back from the target) on today's 26-separating marks with the half-back offset. The face's place is a mean, so for a face of two surfaces the start lies between them. That is why the planes still close about 11% wrongly.

## Cost

Measured on the CPU for this frame. The GPU time is not measured.

- **Memory:** a plane packs into 64 bits: the normal as 2 × 12 bits, the offset as 16 bits, the bin's facing as 3 bits and the 16-bit mask. An empty mask marks an empty slot. 6 planes are 48 bytes per cell, 673,152 bytes for the 14,024 cells, against 224,384 bytes for today's two sets of marks. The 18 bins are 576 bytes per cell (7 sum words and 1 mask word each), 8.08 MB that live only from the capture to the reduce pass. The frame writes `sweepPrep` (512 bytes per cell) and `field` only after that, so the bins can share their memory if no pass reads them across frames. The build must check that.
- **Capture:** on this frame, with every level fitted from every triangle, the planes take 57,895 center samples (16,692, 16,582 and 24,621 by level) of 7 atomic adds each, 48,886 mask-only samples of 7 adds, and 106,781 atomic ORs of mask bits. That is about 855,000 atomic writes. The GPU captures a coarse level only outside the finer grid and restricts the rest, so this is an upper bound. The paint capture already does 14 atomic adds per sample at the same columns.
- **Reduce:** one invocation per cell reads its 18 bins and writes 6 planes.
- **Reader, per pixel:** about 5.0 corner segments per pixel, with 5.1 plane tests per segment. P with the gate takes 5.6 bilinear plane samples per corner plus 4.2 sub-voxel reads for the gate. A plane test reads 8 bytes and does one dot product and one division. The read cost of #137 should not grow, but only a GPU A/B can say.
- **Taps:** one segment per tap, 0.74 plane tests per segment, against 16 rays per tap today.
- **Face visibility:** one segment per neighbor center, against up to three walks and a walk back today.

## What planes do not fix

- **The sweep's blur.** With the exact lobes, the planes' reader gives 0.091 on the dark right wall. With the sweep's lobes it gives 0.040. The sweep moves light along 32 fixed directions through bilinear taps, so its light spreads sideways and is lost where taps stop at a surface. The feet keep 0.032 and 0.033 against the exact reader's 0.061 and 0.055 for the same reason.
- **The reader's corner cells.** Their centers lie up to half a cell from the point. At a crease, the exact reader closes the corners behind the other wall and draws a thin dark line, and the planes draw the same line. At the 12 remaining real leak pixels the exact reader is itself 0.11 to 0.20 above the ray count.

## Reproduce

The inputs are the frame dump of PR #129's third research round (`volume.bin`, `tris.bin`, `tags.bin`, `camera.txt`, `pixels.txt`) and the exact lobes (`exact_lobes.f64`, 14,024 × 6 doubles), as in `docs/research/cabin-open-share-fix/`. They are not in the repository (53 MB).

```bash
gcc -O3 -fopenmp -o planes tools/planes.c -lm
MARKS=planes PMC=2 PB=3 PK=6 PMARGIN=0.125 TAPS=round BUNDLE=0 EDGE=rays FRAME=4 ./planes volume.bin tris.bin tags.bin camera.txt pixels.txt exact_lobes.f64 runs/F_planes
python3 -I tools/stats.py runs exact=F_exact today=F_gpu P_gate=P_glsl planes=F_planes
python3 -I tools/viz.py runs open-share-marked.png 3 plain:F_truth plain:F_exact F_gpu P_glsl F_planes
python3 -I tools/crop.py runs wall-foot-left.png 0 160 160 270 3 F_truth F_exact F_gpu P_glsl F_planes
```

`runs.txt` lists every run of this study with its switches. `tools/planes.c` lists every switch at its top. `stats.py`, `viz.py` and `leaks.py` read `F_exact` and `F_truth` from the runs folder.
