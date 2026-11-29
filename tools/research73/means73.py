"""RESEARCH tool code of #73, never for merge: the mean levels of regions of 8-bit captures.
usage: means73.py corridor|grid <out.json> <png>...
corridor: #67's six regions of the corridor walk (rectangles x, y, width, height at 1280 x 720, scaled to the image).
grid: the nine cells of a 3 x 3 grid over the image.
Each mean is of the sRGB-coded red, green and blue values (0 to 255) and of their average, per image."""
import json
import sys

import numpy as np
from PIL import Image

CORRIDOR = {"dark canopy": (1100, 150, 150, 100), "overhead panel": (770, 65, 120, 130), "left wall": (20, 350, 200, 150),
            "cabin floor": (700, 600, 200, 80), "console beside the display": (852, 515, 30, 25),
            "right wall": (980, 560, 70, 140)}
GRID = {f"{row} {col}": ((c * 1280) // 3, (r * 720) // 3, 1280 // 3, 720 // 3)
        for r, row in enumerate(("top", "middle", "bottom")) for c, col in enumerate(("left", "center", "right"))}


def means(path, regions):
    a = np.asarray(Image.open(path).convert("RGB")).astype(np.float64)
    s = a.shape[1] / 1280
    out = {}
    for name, (x, y, w, h) in regions.items():
        r = a[int(y * s):int((y + h) * s), int(x * s):int((x + w) * s)].reshape(-1, 3).mean(axis=0)
        out[name] = [round(float(v), 3) for v in r] + [round(float(r.mean()), 3)]
    return out


regions = CORRIDOR if sys.argv[1] == "corridor" else GRID
json.dump({p.split("/")[-1]: means(p, regions) for p in sys.argv[3:]}, open(sys.argv[2], "w"), indent=0)
