"""Research tool code of #47's layer-rule videos. For one video (main's take and the layer rule's take of one script):
the grid snaps by frame (from the layer take's dumps, one per frame), the largest change of each region's mean red
(8-bit sRGB) between two neighbor frames for main and for the rule, and the largest change of the rule's difference from
main between two neighbor frames (a step that only the rule has). It also writes the side-by-side frames, main left.
usage: frames.py <deck|cockpit> <caption>"""
import glob
import json
import math
import os
import sys

import numpy as np
from PIL import Image, ImageDraw

name, caption = sys.argv[1], sys.argv[2]
V = os.path.dirname(os.path.abspath(__file__))
REGIONS = {
    "deck": {"left hull wall, low": (30, 330, 200, 180), "dark right wall": (1060, 190, 200, 230),
             "lit right wall": (885, 230, 175, 190), "far ceiling over the door": (410, 40, 360, 120),
             "floor in front": (130, 540, 255, 165), "floor at the left wall's foot": (110, 520, 180, 50),
             "floor at the right wall's foot": (960, 490, 160, 60)},
    "cockpit": {"dark canopy": (1100, 150, 150, 100), "overhead panel": (770, 65, 120, 130), "left wall": (20, 350, 200, 150),
                "cabin floor": (700, 600, 200, 80), "console beside the display": (852, 515, 30, 25),
                "right wall": (980, 560, 70, 140)},
}[name]
main_files = sorted(glob.glob(f"{V}/{name}-main/{name}-*.png"))
rule_files = sorted(glob.glob(f"{V}/{name}-layer/{name}-*.png"))
assert len(main_files) == len(rule_files) > 1, (len(main_files), len(rule_files))
# The snaps, from the dumps of the rule's take: dump p<tick> follows frame (tick - first tick).
dumps = sorted(glob.glob(f"{V}/{name}-layer/p*.json"))
pos = []
for p in dumps:
    d = json.load(open(p))
    cam = [e for e in d["entities"] if e["id"] == d["camera"]][0]
    pos.append(cam["pose"]["position"])
snaps = {w: [] for w in (0.25, 0.5, 1.0, 2.0)}
for i in range(1, len(pos)):
    for w in snaps:
        for a in range(3):
            if math.floor(pos[i - 1][a] / w + 0.5) != math.floor(pos[i][a] / w + 0.5):
                snaps[w].append((i, "xyz"[a]))
print(f"{name}: {len(main_files)} frames; camera from {[round(v, 2) for v in pos[0]]} to {[round(v, 2) for v in pos[-1]]} (m, in its frame)")
for w, s in snaps.items():
    print(f"  snaps of the {w} m grid (frame where the new grid first shows, axis): {s}")
def means(files):
    out = np.zeros((len(files), len(REGIONS)))
    for i, f in enumerate(files):
        x = np.asarray(Image.open(f).convert("RGB"), dtype=np.float64)[..., 0]
        for j, (rx, ry, rw, rh) in enumerate(REGIONS.values()):
            out[i, j] = x[ry:ry + rh, rx:rx + rw].mean()
    return out
m, r = means(main_files), means(rule_files)
print("| Region | main: largest change between neighbor frames (frame) | rule: same (frame) | rule minus main: largest change (frame) |")
print("|---|---|---|---|")
snapframes = {i: w for w, s in snaps.items() for i, _ in s}
for j, region in enumerate(REGIONS):
    dm, dr, dd = np.diff(m[:, j]), np.diff(r[:, j]), np.diff(r[:, j] - m[:, j])
    im, ir, idd = int(np.argmax(abs(dm))), int(np.argmax(abs(dd))), int(np.argmax(abs(dd)))
    ir = int(np.argmax(abs(dr)))
    tag = lambda i: f"{i + 1}" + (f", snap {snapframes[i + 1]} m" if i + 1 in snapframes else "")
    print(f"| {region} | {dm[im]:+.2f} ({tag(im)}) | {dr[ir]:+.2f} ({tag(ir)}) | {dd[idd]:+.2f} ({tag(idd)}); median |d| {np.median(abs(dd)):.2f} |")
np.savez(f"{V}/{name}-means.npz", main=m, rule=r, regions=list(REGIONS))
out = f"{V}/{name}-pairs"
os.makedirs(out, exist_ok=True)
for i, (a, b) in enumerate(zip(main_files, rule_files)):
    A, B = Image.open(a).convert("RGB"), Image.open(b).convert("RGB")
    W, H = A.size
    img = Image.new("RGB", (2 * W + 8, H + 44), (0, 0, 0))
    img.paste(A, (0, 44)); img.paste(B, (W + 8, 44))
    dr = ImageDraw.Draw(img)
    dr.text((6, 4), caption, fill=(255, 255, 255))
    tags = [f"{w} m grid snaps" for w, s in snaps.items() if any(k == i for k, _ in s)]
    dr.text((6, 24), f"frame {i:03d}   LEFT main   RIGHT layer rule   {'  '.join(tags)}", fill=(255, 255, 0) if tags else (255, 255, 255))
    img.save(f"{out}/{i:06d}.png")
