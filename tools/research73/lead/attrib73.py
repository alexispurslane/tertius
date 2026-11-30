"""Research tool code of #73, #67, #74 and #75: puts each patch of a walk into one of three sets.

The patches are those of patches73.py on the walk as the eye sees it (the head's base walk, the whole picture along its
own flow). For each event, at the frame of its largest patch t, over that patch's mask M, with c the patch's mean change
(levels of luminance) from frame t - back (1 for a step, the span for a fade):

- the GRID g explains |D_g| of it, where D_g is the mean over M of the walk with grid g moved by one cell less the base
  walk at frame t: what the picture changes there when only that grid's placement moves. A step counts a grid only on a
  frame where that grid snaps; a fade counts every grid, because a fine grid's fade toward its border moves without a
  snap.
- the environment map's LAG explains |dL|, where L is the base walk less the walk without the lag (every face redrawn
  each draw), and dL is its change from frame t - back to t along the base walk's flow, over M.
- The patch goes to the set that explains the most of it, if that is at least half of |c|; otherwise to the VIEW (real
  change from the view: the screen tracer's hits, glare, the person walking ahead; or a cause this run does not hold).

usage: attrib73.py <part2 folder> <patches.json of the base walk> <snaps table> <out.md>"""
import json
import re
import sys

import cv2
import numpy as np

import patches73 as P

folder, events_file, snaps_file, out = sys.argv[1:5]
events = json.load(open(events_file))
snaps = {}
for line in open(snaps_file):
    m = re.match(r"\| (\d+) \| ([^|]+) \|", line)
    if m:
        snaps[int(m.group(1))] = m.group(2).strip()


def walk(name):
    return P.read_video(f"{folder}/{name}", "whole")


base, nolag = walk("head-base"), walk("head-nolag")
grids = {g: walk(f"head-g{i}") for i, g in enumerate(("0.25 m", "0.5 m", "1 m"))}
h, w = base[0].shape[:2]
sigma = 0.015 * h


def smoothed(d):
    return P.smooth(d, np.ones(d.shape, bool), sigma)


rows, counts = [], {}
for e in events:
    top = e["top"]
    t = top["frame"]
    back = 1 if e["kind"] == "step" else 10
    # The patch's mask again, from its box: the events file keeps no masks, so the measure is rerun for this frame.
    d, valid = P.change(base[t - back], base[t])
    d = P.smooth(d, valid, sigma)
    found = [mask for sign, mask in P.components(d, 3.0 if back == 1 else 6.0, 0.01 * h * w)
             if sign == (1 if top["mean"] > 0 else -1)]
    if not found:
        continue
    cx, cy = (int(v * w / 1280) for v in top["center"])
    mask = max(found, key=lambda m: m[min(cy, h - 1), min(cx, w - 1)] * 1e9 + m.sum())
    c = float(np.nanmean(d[mask]))
    explained = {}
    for g, frames in grids.items():
        if e["kind"] == "step" and not (t in snaps and g + " " in snaps[t] + " "):
            continue
        dg = smoothed(P.luminance(frames[t]) - P.luminance(base[t]))
        explained[f"grid {g}"] = abs(float(np.nanmean(dg[mask])))
    mx, my, ok = P.flow_between(base[t - back], base[t])
    lag0 = P.luminance(base[t - back]) - P.luminance(nolag[t - back])
    lag1 = P.luminance(base[t]) - P.luminance(nolag[t])
    dl = P.smooth(lag1 - cv2.remap(lag0, mx, my, cv2.INTER_LINEAR, borderMode=cv2.BORDER_REPLICATE), ok, sigma)
    explained["map lag"] = abs(float(np.nanmean(dl[mask])))
    best = max(explained, key=explained.get)
    verdict = best if explained[best] >= 0.5 * abs(c) else "view"
    key = verdict + (f" ({e['kind']})" if verdict.startswith("grid") else "")
    counts[key] = counts.get(key, 0) + 1
    rows.append((e, t, c, explained, verdict))

# The table by cause, in the issues that hold the repairs. A grid's placement explains a step only on that grid's snap,
# and with a whole-cell snap the world lattice stays put: the step comes from the cells that enter or leave at the grid's
# faces (#75). A grid's fade toward its border is #75's other half. The data here cannot split #68 or #80 off #75.
ISSUE = {"grid 0.25 m (step)": "#75 (cells at a border, 0.25 m snap)", "grid 0.5 m (step)": "#75 (cells at a border, 0.5 m snap)",
         "grid 1 m (step)": "#75 (cells at a border, 1 m snap)", "grid 0.25 m (fade)": "#75 (fade between grids, 0.25 m)",
         "grid 0.5 m (fade)": "#75 (fade between grids, 0.5 m)", "grid 1 m (fade)": "#75 (fade of the 1 m grid)",
         "map lag": "#74 (the environment map's lag)", "view": "none (real change from the view)"}
weights, kinds, certain = {}, {}, {}
for e, t, c, ex, verdict in rows:
    key = verdict + (f" ({e['kind']})" if verdict.startswith("grid") else "")
    weights[key] = weights.get(key, 0) + e["top"]["area"] / 100 * abs(c)
    kinds.setdefault(key, {"step": 0, "fade": 0})[e["kind"]] += 1
    ranked = sorted(ex.values(), reverse=True) + [0.0]
    sure = verdict != "view" and ranked[0] >= 0.8 * abs(c) and ranked[1] < 0.3 * abs(c)
    certain[key] = certain.get(key, 0) + int(sure)
n_step = sum(k["step"] for k in kinds.values())
n_fade = sum(k["fade"] for k in kinds.values())
total_w = sum(weights.values())
cause_lines = ["| cause | step patches | fade patches | changed area x levels | certain / best reading | issue |",
               "|---|---|---|---|---|---|"]
for key in sorted(weights, key=lambda k: -weights[k]):
    k = kinds[key]
    cause_lines.append(f"| {key} | {k['step']} ({k['step'] / max(n_step, 1):.0%}) | {k['fade']} ({k['fade'] / max(n_fade, 1):.0%}) | "
                       f"{weights[key]:.2f} ({weights[key] / total_w:.0%}) | {certain[key]} / {k['step'] + k['fade'] - certain[key]} | "
                       f"{ISSUE[key]} |")
open(out.replace(".md", "-causes.md"), "w").write("\n".join(cause_lines) + "\n")
print("\n".join(cause_lines))
lines = [f"Attribution of {len(rows)} patch events of the head's base walk (events file {events_file}).", "",
         "| set | events | share |", "|---|---|---|"]
for key in sorted(counts, key=lambda k: -counts[k]):
    lines.append(f"| {key} | {counts[key]} | {counts[key] / len(rows):.0%} |")
lines += ["", "| # | kind | frames | surface | center | change c | explained: " + ", ".join(
    ["grid 0.25 m", "grid 0.5 m", "grid 1 m", "map lag"]) + " | set | snap at the largest |", "|---|---|---|---|---|---|---|---|---|"]
for i, (e, t, c, ex, verdict) in enumerate(rows, 1):
    cells = ", ".join(f"{ex[k]:.1f}" if k in ex else "-" for k in ("grid 0.25 m", "grid 0.5 m", "grid 1 m", "map lag"))
    lines.append(f"| {i} | {e['kind']} | {e['first'] - (10 if e['kind'] == 'fade' else 0)} to {e['last']} | "
                 f"{e['top']['surface']} | {e['top']['center']} | {c:+.1f} | {cells} | {verdict} | {snaps.get(t, 'none')} |")
open(out, "w").write("\n".join(lines) + "\n")
print("\n".join(lines[:12]))
