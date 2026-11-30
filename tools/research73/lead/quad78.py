"""Research tool code of #73 for #78: does 2 x 2 estimates per face leave less wrong first-bounce light than the one
place that ships? For each packed dump of the research hook at 5955ab848, the wrong light per grid (0.25, 0.5, 1 m) of
variant 11 (the place that ships: the surface's place 5 cm off it) and variant 10 (the face's four quadrants, each at its
own samples' place 5 cm off, averaged by area), against the yardstick (variant 8, the area-weighted mean light of the
face's first 16 fragments). The wrong light of a grid is as standoff73.py defines it.

usage: quad78.py <name>=<npz>:<pose json> ..."""
import sys

import numpy as np

import analysis73 as A
import replay67 as r

print("| Scene | Faces with paint | One place, 5 cm (ships): 0.25, 0.5, 1 m | 2 x 2 places, 5 cm: 0.25, 0.5, 1 m |")
print("|---|---|---|---|")
for arg in sys.argv[1:]:
    name, files = arg.split("=", 1)
    npz, pose = files.split(":")
    f = A.Frame(npz, pose)
    col = f.own_color[f.paint_faces]
    light = f.P.light[f.rows].astype(np.float64)
    levels = np.array([m[0] for m in f.meta])
    assert np.isfinite(light[:, 10:12]).all(), "a quadrant or shipping estimate is not finite"
    truth = r.reflected(col, light[:, 8, 0:3], light[:, 8, 3:6])
    cells = []
    for v in (11, 10):
        sent = r.reflected(col, light[:, v, 0:3], light[:, v, 3:6])
        wrong = [np.abs(sent - truth)[levels == l].sum() / max(truth[levels == l].sum(), 1e-9) for l in range(r.LEVELS)]
        cells.append(", ".join(f"{w:.3f}" for w in wrong))
    print(f"| {name} (tick {f.tick}) | {len(f.paint_faces)} | " + " | ".join(cells) + " |")
