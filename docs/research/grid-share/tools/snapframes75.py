"""Tool code of #75: the frames at which a walk with the snap place of one grid moved (TERTIUS_DEBUG_VOLUME_SNAP) differs
from the base walk at all, and the largest per-region mean |difference| there, unsmoothed and smoothed as
offset75.py smooths, in levels of 255 of the luminance. usage: snapframes75.py <base folder> <moved folder> <label>"""
import sys

import numpy as np

import patches73 as P

base = P.read_video(sys.argv[1], "whole")
moved = P.read_video(sys.argv[2], "whole")
h, w = base[0].shape[:2]
ys, xs = np.mgrid[0:h, 0:w]
fx, fy = xs / w, ys / h
left, right = fx < 0.3, fx > 0.7
mid = ~left & ~right
regions = {"left wall": left, "right wall": right, "ceiling": mid & (fy < 0.35), "floor": mid & (fy > 0.65),
           "far end": mid & (fy >= 0.35) & (fy <= 0.65)}
frames = []
for t in range(min(len(base), len(moved))):
    raw = P.luminance(moved[t]) - P.luminance(base[t])
    if not np.any(raw):
        continue
    sm = np.abs(P.smooth(raw, np.ones_like(raw, bool), 0.015 * h))
    worst = max(((float(np.abs(raw[m]).mean()), float(np.nanmean(sm[m])), r) for r, m in regions.items()), key=lambda x: x[1])
    frames.append((t, worst, float(np.abs(raw).max())))
print(f"{sys.argv[3]}: {len(frames)} frames differ of {len(base)}")
for t, (rawm, smm, r), peak in frames:
    print(f"  frame {t}: largest region {r}: mean |d| {rawm:.3f} (smoothed {smm:.3f}), largest pixel {peak:.1f}")
