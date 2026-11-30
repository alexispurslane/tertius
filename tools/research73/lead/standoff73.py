"""Research tool code of #73: fork 1's replay. For each packed dump of the research hook at 17826d234, the wrong
first-bounce light per grid of the one-word place (the cell's center with the surface's place along the face's axis)
and the three-word place (the surface's 3D place), each at stand-offs of 0, 0.05, 0.1 and 0.2 cell.

The wrong light of a grid is the sum over its faces with own paint of |sent - truth| (area x radiance, rgb summed) over
the sum of truth: `sent` is the variant's light reflected by the face's own paint, and `truth` the yardstick's (variant
8, the area-weighted mean light of the face's first 16 fragments).

usage: standoff73.py <name>=<npz>:<pose json> ..."""
import sys

import numpy as np

import analysis73 as A
import replay67 as r

STANDOFFS = (0.0, 0.05, 0.1, 0.2)
VARIANTS = {"one word": (1, 2, 3, 4), "three words": (5, 6, 7, 9)}

print("| Scene | Place | " + " | ".join(f"stand-off {s} cell: 0.25, 0.5, 1 m" for s in STANDOFFS) + " |")
print("|---|---|" + "---|" * len(STANDOFFS))
for arg in sys.argv[1:]:
    name, files = arg.split("=", 1)
    npz, pose = files.split(":")
    f = A.Frame(npz, pose)
    col = f.own_color[f.paint_faces]
    light = f.P.light[f.rows].astype(np.float64)
    levels = np.array([m[0] for m in f.meta])
    truth = r.reflected(col, light[:, 8, 0:3], light[:, 8, 3:6])
    for place, variants in VARIANTS.items():
        cells = []
        for v in variants:
            sent = r.reflected(col, light[:, v, 0:3], light[:, v, 3:6])
            wrong = [np.abs(sent - truth)[levels == l].sum() / max(truth[levels == l].sum(), 1e-9) for l in range(r.LEVELS)]
            cells.append(", ".join(f"{w:.3f}" for w in wrong))
        print(f"| {name} (tick {f.tick}, {len(f.paint_faces)} faces) | {place} | " + " | ".join(cells) + " |")
