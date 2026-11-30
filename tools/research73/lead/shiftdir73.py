"""Research tool code of #73 and #75: which move of the 0.5 m grid changes the walls where the 0.5 m grid's z snaps step.

For each step event of the head's base walk that attrib73.py gave to the 0.5 m grid, at the frame t of its largest patch,
over that patch's mask M (rebuilt as attrib73.py rebuilds it), the mean over M of the walk with the 0.5 m grid moved by
one cell along +z, +x, +y and -z, less the base walk at frame t, in levels of luminance. A whole-cell move keeps the
world lattice, so a move that changes M by about the step's own size shows that the wall's light depends on where the
grid stands along that axis.

usage: shiftdir73.py <part2 folder> <patches.json of the base walk> <attribution.md> <out.md>"""
import json
import re
import sys

import numpy as np

import patches73 as P

folder, events_file, attribution, out = sys.argv[1:5]
events = json.load(open(events_file))
picked = set()
for line in open(attribution):
    m = re.match(r"\| (\d+) \| step \| \d+ to \d+ \| [^|]+ \| [^|]+ \| [^|]+ \| [^|]+ \| grid 0.5 m \|", line)
    if m:
        picked.add(int(m.group(1)))
walks = {"+z": "head-g1", "+x": "head-g1x", "+y": "head-g1y", "-z": "head-g1zneg"}
base = P.read_video(f"{folder}/head-base", "whole")
moved = {k: P.read_video(f"{folder}/{v}", "whole") for k, v in walks.items()}
h, w = base[0].shape[:2]
sigma = 0.015 * h
lines = ["| # | frame | surface | step c | " + " | ".join(f"moved {k}" for k in walks) + " |",
         "|---|---|---|---|" + "---|" * len(walks)]
sums = {k: [] for k in walks}
steps = []
# attrib73.py numbers its rows in the order of the events it kept, so this loop keeps the same numbering.
row = 0
for e in events:
    top = e["top"]
    t = top["frame"]
    back = 1 if e["kind"] == "step" else 10
    d, valid = P.change(base[t - back], base[t])
    d = P.smooth(d, valid, sigma)
    found = [mask for sign, mask in P.components(d, 3.0 if back == 1 else 6.0, 0.01 * h * w)
             if sign == (1 if top["mean"] > 0 else -1)]
    if not found:
        continue
    row += 1
    if row not in picked:
        continue
    cx, cy = (int(v * w / 1280) for v in top["center"])
    mask = max(found, key=lambda m: m[min(cy, h - 1), min(cx, w - 1)] * 1e9 + m.sum())
    c = float(np.nanmean(d[mask]))
    cells = []
    for k, frames in moved.items():
        dk = P.smooth(P.luminance(frames[t]) - P.luminance(base[t]), np.ones(d.shape, bool), sigma)
        v = float(np.nanmean(dk[mask]))
        sums[k].append(abs(v))
        cells.append(f"{v:+.1f}")
    steps.append(abs(c))
    lines.append(f"| {row} | {t} | {top['surface']} | {c:+.1f} | " + " | ".join(cells) + " |")
lines += ["", f"Median |step| {np.median(steps):.1f} over {len(steps)} events; median |change| per move: "
          + ", ".join(f"{k} {np.median(v):.1f}" for k, v in sums.items())]
open(out, "w").write("\n".join(lines) + "\n")
print("\n".join(lines[-3:]))
