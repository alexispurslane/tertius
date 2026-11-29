"""Research tool code of #47: the mean of a cockpit film's frames, and the change of each region of the #47 table
against a reference film, in 8-bit sRGB levels (R, G, B). The first row gives the reference's own means. The first five
regions are those of the #20 study (docs/research/cockpit-helmet-light/tools/cases_table.py on
t3/restore-panel-orange-light); the right wall (its lit strip right of the console) and the whole frame are #47's.
usage (dev shell python): cockpit_regions.py <reference film folder> <film folder>... ; writes <film>/mean.png."""
import sys, glob
import numpy as np
from PIL import Image

REGIONS = {"dark canopy": (1100, 150, 150, 100), "overhead panel": (770, 65, 120, 130), "left wall": (20, 350, 200, 150),
           "cabin floor": (700, 600, 200, 80), "console beside the display": (852, 515, 30, 25), "right wall": (980, 560, 70, 140),
           "whole frame": (0, 0, 1280, 720)}


def mean(folder):
    files = sorted(glob.glob(f"{folder}/cockpit-*.png"))
    m = sum(np.asarray(Image.open(f).convert("RGB"), dtype=np.float64) for f in files) / len(files)
    Image.fromarray(np.clip(m + 0.5, 0, 255).astype(np.uint8)).save(f"{folder}/mean.png")
    return m, len(files)


def region(img, r):
    x, y, w, h = r
    return img[y:y + h, x:x + w].reshape(-1, 3).mean(0)


ref, films = sys.argv[1], sys.argv[2:]
base, n = mean(ref)
print(f"reference {ref}: {n} frames")
print("| Film | " + " | ".join(REGIONS) + " |")
print("|---|" + "---|" * len(REGIONS))
print(f"| {ref} itself | " + " | ".join("({:.1f}, {:.1f}, {:.1f})".format(*region(base, r)) for r in REGIONS.values()) + " |")
for f in films:
    m, k = mean(f)
    cells = []
    for r in REGIONS.values():
        d = region(m, r) - region(base, r)
        cells.append(f"({d[0]:+.1f}, {d[1]:+.1f}, {d[2]:+.1f})")
    print(f"| {f} ({k} frames) | " + " | ".join(cells) + " |")
