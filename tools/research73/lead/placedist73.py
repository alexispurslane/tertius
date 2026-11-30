"""Research tool code of #73: the error of the shipped estimate's place in meters per grid, as #73's Expected item 3 asks.
For each face with paint, the distance from the surface place (the three words) and from the estimate's place (the
surface place 5 cm along the surface's summed normal) to the nearest of the face's first 16 captured fragments.
usage: placedist73.py <name>=<npz>:<pose json> ..."""
import sys

import numpy as np

import analysis73 as A
import replay67 as r

print("| Scene | Surface place to own surface, largest / median (m): 0.25, 0.5, 1 m | Estimate's place (5 cm off) to own surface, largest / median (m): 0.25, 0.5, 1 m |")
print("|---|---|---|")
for arg in sys.argv[1:]:
    name, files = arg.split("=", 1)
    npz, pose = files.split(":")
    f = A.Frame(npz, pose)
    place = {l: [] for l in range(r.LEVELS)}
    estimate = {l: [] for l in range(r.LEVELS)}
    for j in range(len(f.paint_faces)):
        level, n, center, surface, fragments = f.face_geometry(j)
        place[level].append(A.nearest(surface, fragments))
        estimate[level].append(A.nearest(surface + 0.05 * n, fragments))
    def stats(d):
        return ", ".join(f"{np.nanmax(d[l]):.3f} / {np.nanmedian(d[l]):.3f}" for l in range(r.LEVELS))
    print(f"| {name} (tick {f.tick}) | {stats(place)} | {stats(estimate)} |")
