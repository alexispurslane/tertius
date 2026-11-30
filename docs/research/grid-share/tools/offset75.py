"""Research tool code of #75 (offset67.py of #67 and #73, with the builds and grids as arguments): what the picture changes when ONLY a grid's placement moves by one cell.

For each frame of the corridor walk, the base walk against the walk with grid g moved by one whole cell along z (the
hook TERTIUS_DEBUG_VOLUME_SHIFT): the per-pixel luminance difference, smoothed as patches73.py smooths it, without
glare. Per screen region (the patch measure's surfaces: left wall x < 0.3, right wall x > 0.7, ceiling y < 0.35, floor
y > 0.65, far end the rest) and for the whole frame: the mean |difference| in the frame, then over the walk its largest
and median value, in levels of luminance (0 to 255).

usage: offset75.py <folder> <out.md> <build>:<grid index>,... ..."""
import sys

import numpy as np

import patches73 as P

folder, out = sys.argv[1:3]
plan = {a.split(":")[0]: [int(x) for x in a.split(":")[1].split(",")] for a in sys.argv[3:]}
lines = ["| build | grid moved | region | largest (levels) | at frame | median (levels) | 95th pixel of the largest frame |",
         "|---|---|---|---|---|---|---|"]
for build in plan:
    base = P.read_video(f"{folder}/{build}-base", "whole")
    h, w = base[0].shape[:2]
    ys, xs = np.mgrid[0:h, 0:w]
    fx, fy = xs / w, ys / h
    left, right = fx < 0.3, fx > 0.7
    mid = ~left & ~right
    regions = {"left wall": left, "right wall": right, "ceiling": mid & (fy < 0.35), "floor": mid & (fy > 0.65),
               "far end": mid & (fy >= 0.35) & (fy <= 0.65), "whole frame": np.ones((h, w), bool)}
    radius = int(0.04 * h)
    for i, g in enumerate(("0.25 m", "0.5 m", "1 m")):
        if i not in plan[build]:
            continue
        moved = P.read_video(f"{folder}/{build}-g{i}", "whole")
        per = {r: [] for r in regions}
        pix = {r: [] for r in regions}
        for t in range(min(len(base), len(moved))):
            valid = ~P.glare(base[t], radius) & ~P.glare(moved[t], radius)
            d = np.abs(P.smooth(P.luminance(moved[t]) - P.luminance(base[t]), valid, 0.015 * h))
            for r, m in regions.items():
                v = d[m]
                v = v[np.isfinite(v)]
                per[r].append(float(v.mean()) if v.size else 0.0)
                pix[r].append(float(np.percentile(v, 95)) if v.size else 0.0)
        for r in regions:
            a = np.array(per[r])
            t = int(a.argmax())
            lines.append(f"| {build} | {g} | {r} | {a.max():.2f} | {t} | {np.median(a):.2f} | {pix[r][t]:.1f} |")
    print(build, "done", flush=True)
open(out, "w").write("\n".join(lines) + "\n")
print("\n".join(lines))
