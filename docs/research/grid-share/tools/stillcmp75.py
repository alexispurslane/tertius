"""Tool code of #75: compares settled stills of two trees, B against A, per region: the mean luminance difference
B - A (signed, so + means that B adds light) and the mean |B - A|, in levels of 255 of the Rec. 709 luminance of the
8-bit sRGB captures, and the share of the region's pixels that change by more than 3 levels.
Regions: the frame, and a 3 x 3 grid of it. usage: stillcmp75.py <A.png> <B.png> <label>"""
import sys

import numpy as np
from PIL import Image


def lum(p):
    a = np.asarray(Image.open(p).convert("RGB")).astype(np.float64)
    return a @ np.array([0.2126, 0.7152, 0.0722])


a, b, label = lum(sys.argv[1]), lum(sys.argv[2]), sys.argv[3]
d = b - a
h, w = d.shape
rows = [("frame", d)]
for r, rn in enumerate(("top", "middle", "bottom")):
    for c, cn in enumerate(("left", "center", "right")):
        rows.append((f"{rn} {cn}", d[r * h // 3:(r + 1) * h // 3, c * w // 3:(c + 1) * w // 3]))
print(f"{label}: " + "; ".join(f"{n} {x.mean():+.2f} / {np.abs(x).mean():.2f} / {100 * (np.abs(x) > 3).mean():.0f}%"
                              for n, x in rows))
