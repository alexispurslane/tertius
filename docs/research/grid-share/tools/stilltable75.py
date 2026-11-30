"""Tool code of #75: one table of the settled stills of every tree against main: per scene and tree, the frame's mean
signed luminance difference (tree - main) and mean |difference|, and the 3 x 3 region with the largest |signed mean|,
in levels of 255 of the Rec. 709 luminance of the 8-bit sRGB captures. usage: stilltable75.py <stills dir>"""
import sys

import numpy as np
from PIL import Image


def lum(p):
    return np.asarray(Image.open(p).convert("RGB")).astype(np.float64) @ np.array([0.2126, 0.7152, 0.0722])


d0 = sys.argv[1]
names = ("top left", "top center", "top right", "middle left", "middle center", "middle right", "bottom left",
         "bottom center", "bottom right")
print("| scene | tree (fine, fine, outer) | frame signed | frame abs | largest region | its signed mean |")
print("|---|---|---|---|---|---|")
for s in ("corridor", "cockpit", "deck", "hallway"):
    a = lum(f"{d0}/{s}-main.png")
    h, w = a.shape
    import os
    for t, cells in (("h16", "16, 16, 18"), ("f18", "18, 18, 18"), ("o20", "16, 16, 20"), ("b20", "18, 18, 20"),
                     ("o22", "16, 16, 22"), ("b22", "18, 18, 22"), ("e18", "span variant 16, 16, 18"), ("e20", "span variant 16, 16, 20"), ("s18", "span variant 18, 18, 18")):
        if not os.path.exists(f"{d0}/{s}-{t}.png"):
            continue
        d = lum(f"{d0}/{s}-{t}.png") - a
        reg = [d[r * h // 3:(r + 1) * h // 3, c * w // 3:(c + 1) * w // 3].mean() for r in range(3) for c in range(3)]
        k = int(np.argmax(np.abs(reg)))
        print(f"| {s} | {t} ({cells}) | {d.mean():+.2f} | {np.abs(d).mean():.2f} | {names[k]} | {reg[k]:+.2f} |")
