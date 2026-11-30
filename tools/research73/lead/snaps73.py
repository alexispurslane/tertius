"""Tool code of #73: the walk's table at the grids' snaps. The worker's walk frame j shows the camera of the Mac's tick
1134 + j (the two machines' simulations differ by two ticks here), so the snaps come from the Mac walk's pose dumps.
A grid of width w snaps on an axis when round(position / w) changes (the grids' origin is IEEERemainder(anchor, w)).
For each snap frame and region: each build's step (the region's mean at j less at j - 1, levels of 255) and the signed
mean step of the frames j - 2, j - 1, j + 1 and j + 2 in the same build; the excess is the step less that mean.
usage: snaps73.py <mac walk folder> <main means.json> <per face means.json>"""
import json
import sys

walk, main_file, face_file = sys.argv[1:4]
m, f = json.load(open(main_file)), json.load(open(face_file))
frames = sorted(m)
regions = list(m[frames[0]])
pos = []
import os
frames = [k for j, k in enumerate(frames) if os.path.exists(f"{walk}/p0{1134 + j}.json")]
for j in range(len(frames)):
    d = json.load(open(f"{walk}/p0{1134 + j}.json"))
    cam = [e for e in d["entities"] if e["id"] == d["camera"]][0]["pose"]
    pos.append((cam["frame"], cam["position"]))
def level(d, j, r):
    return d[frames[j]][r][3]
def step(d, j, r):
    return level(d, j, r) - level(d, j - 1, r)
snaps = []
for j in range(1, len(frames)):
    if pos[j][0] != pos[j - 1][0]:
        snaps.append((j, "frame change"))
        continue
    for w, name in ((0.25, "0.25 m"), (0.5, "0.5 m"), (1.0, "1 m")):
        for a, axis in enumerate("xyz"):
            if round(pos[j][1][a] / w) != round(pos[j - 1][1][a] / w):
                snaps.append((j, f"{name} {axis}"))
by_frame = {}
for j, what in snaps:
    by_frame.setdefault(j, []).append(what)
worst = {r: (0.0, None) for r in regions}
print("| frame | grids that snap | region | main step | main mean of 4 around | per face step | per face mean of 4 around | per face excess |")
print("|---|---|---|---|---|---|---|---|")
for j in sorted(by_frame):
    if j < 3 or j > len(frames) - 3:
        continue
    for r in regions:
        around = [k for k in (j - 2, j - 1, j + 1, j + 2)]
        mm = sum(step(m, k, r) for k in around) / 4
        fm = sum(step(f, k, r) for k in around) / 4
        excess = step(f, j, r) - fm
        if abs(excess) > abs(worst[r][0]):
            worst[r] = (excess, j)
        print(f"| {j} | {', '.join(by_frame[j])} | {r} | {step(m, j, r):+.2f} | {mm:+.2f} | {step(f, j, r):+.2f} | {fm:+.2f} | {excess:+.2f} |")
print()
print("Largest per face excess at a snap, per region (bound 1.0 level):")
for r in regions:
    print(f"  {r}: {worst[r][0]:+.2f} at frame {worst[r][1]}")
print("frames with a snap:", sorted(by_frame))

print()
print("Control: the largest |excess| per region at snap frames and at frames without a snap, per build")
print("| region | main at snaps | main without | per face at snaps | per face without |")
print("|---|---|---|---|---|")
for r in regions:
    row = []
    for d in (m, f):
        def excess(j):
            return step(d, j, r) - sum(step(d, k, r) for k in (j - 2, j - 1, j + 1, j + 2)) / 4
        at = [abs(excess(j)) for j in range(3, len(frames) - 2) if j in by_frame]
        off = [abs(excess(j)) for j in range(3, len(frames) - 2) if j not in by_frame]
        row += [f"{max(at):.2f}", f"{max(off):.2f}"]
    print(f"| {r} | " + " | ".join(row) + " |")
