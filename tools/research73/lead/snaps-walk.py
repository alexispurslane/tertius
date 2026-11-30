"""Tool code of #73: the frames of a walk folder where a grid snaps, from its pose dumps (p0<first + j>.json for frame j),
in the form that patches73.py reads: | frame | grids that snap |. A grid of width w snaps on an axis when
round(position / w) changes.
usage: snaps-walk.py <walk folder> <tick of frame 0>"""
import json
import os
import sys

walk, first = sys.argv[1], int(sys.argv[2])
pos = []
j = 0
while os.path.exists(f"{walk}/p0{first + j}.json"):
    d = json.load(open(f"{walk}/p0{first + j}.json"))
    cam = [e for e in d["entities"] if e["id"] == d["camera"]][0]["pose"]
    pos.append((cam["frame"], cam["position"]))
    j += 1
print("| frame | grids that snap |")
print("|---|---|")
for j in range(1, len(pos)):
    if pos[j][0] != pos[j - 1][0]:
        print(f"| {j} | frame change |")
        continue
    what = [f"{name} {axis}" for w, name in ((0.25, "0.25 m"), (0.5, "0.5 m"), (1.0, "1 m"))
            for a, axis in enumerate("xyz") if round(pos[j][1][a] / w) != round(pos[j - 1][1][a] / w)]
    if what:
        print(f"| {j} | {', '.join(what)} |")
