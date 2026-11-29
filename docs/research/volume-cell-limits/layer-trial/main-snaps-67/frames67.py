"""Research tool code of #67's first measurement: main's corridor walk with the fixed shuttle. From the take's frames and
per-frame dumps: the grid snaps (a grid of width w snaps when the camera's position in its frame crosses (k + 0.5) w on an
axis), each region's mean red (8-bit sRGB) per frame, the largest change at the snaps of each grid, the rows of the
frames 97, 107, 117, 127 and 132, and the frames without a snap (largest and median change). It writes the captioned
frames at full width into walk-frames/ and the pair of neighbor frames at the largest step.
usage: frames67.py <caption>"""
import glob, json, math, os, sys
import numpy as np
from PIL import Image, ImageDraw

caption = sys.argv[1]
S = os.path.dirname(os.path.abspath(__file__))
REGIONS = {"dark canopy": (1100, 150, 150, 100), "overhead panel": (770, 65, 120, 130), "left wall": (20, 350, 200, 150),
           "cabin floor": (700, 600, 200, 80), "console beside the display": (852, 515, 30, 25),
           "right wall": (980, 560, 70, 140)}
files = sorted(glob.glob(f"{S}/walk/cockpit-*.png"))
pos = [[e for e in d["entities"] if e["id"] == d["camera"]][0]["pose"]["position"]
       for d in (json.load(open(p)) for p in sorted(glob.glob(f"{S}/walk/p*.json")))]
assert len(files) == len(pos) == 180, (len(files), len(pos))
snaps = {w: {} for w in (0.25, 0.5, 1.0, 2.0)}
for i in range(1, len(pos)):
    for w in snaps:
        for a in range(3):
            if math.floor(pos[i - 1][a] / w + 0.5) != math.floor(pos[i][a] / w + 0.5):
                snaps[w].setdefault(i, []).append("xyz"[a])
print(f"walk: {len(files)} frames; camera from {[round(v, 2) for v in pos[0]]} to {[round(v, 2) for v in pos[-1]]} (m, in its frame)")
for w, s in snaps.items():
    print(f"  snaps of the {w} m grid (frame, axes): {sorted(s.items())}")
m = np.zeros((len(files), len(REGIONS)))
for i, f in enumerate(files):
    x = np.asarray(Image.open(f).convert("RGB"), dtype=np.float64)[..., 0]
    for j, (rx, ry, rw, rh) in enumerate(REGIONS.values()):
        m[i, j] = x[ry:ry + rh, rx:rx + rw].mean()
np.savez(f"{S}/walk-means.npz", main=m, regions=list(REGIONS))
d = np.zeros_like(m); d[1:] = np.diff(m, axis=0)  # d[i]: the change at frame i from frame i - 1
snapped = set(i for s in snaps.values() for i in s)
grids_at = lambda i: " ".join(f"{w} m" for w, s in snaps.items() if i in s)
print(f"\n{caption}\n1. Largest change at the snaps of each grid, 8-bit sRGB red (frame):")
print("| Grid | " + " | ".join(REGIONS) + " |"); print("|---" * (len(REGIONS) + 1) + "|")
for w, s in snaps.items():
    fr = sorted(s)
    if not fr: print(f"| {w} m | " + " | ".join("no snap" for _ in REGIONS) + " |"); continue
    cells = []
    for j in range(len(REGIONS)):
        k = max(fr, key=lambda i: abs(d[i, j])); cells.append(f"{d[k, j]:+.2f} ({k})")
    print(f"| {w} m | " + " | ".join(cells) + " |")
print("\nThe frames of the old shuttle's rows:")
print("| Frame (grids that snap there) | " + " | ".join(REGIONS) + " |"); print("|---" * (len(REGIONS) + 1) + "|")
for i in (97, 107, 117, 127, 132):
    print(f"| {i} ({grids_at(i) or 'no snap'}) | " + " | ".join(f"{d[i, j]:+.2f}" for j in range(len(REGIONS))) + " |")
quiet = [i for i in range(1, len(files)) if i not in snapped]
print(f"\n2. Frames without a snap ({len(quiet)} of {len(files) - 1}): largest change (frame) and median |change|:")
print("| | " + " | ".join(REGIONS) + " |"); print("|---" * (len(REGIONS) + 1) + "|")
print("| largest | " + " | ".join(f"{d[k, j]:+.2f} ({k})" for j in range(len(REGIONS)) for k in [max(quiet, key=lambda i: abs(d[i, j]))]) + " |")
print("| median abs | " + " | ".join(f"{np.median(abs(d[quiet, j])):.2f}" for j in range(len(REGIONS))) + " |")
snapf = sorted(snapped)
print("| at snaps: median abs | " + " | ".join(f"{np.median(abs(d[snapf, j])):.2f}" for j in range(len(REGIONS))) + " |")
big = max(range(1, len(files)), key=lambda i: abs(d[i]).max())
print(f"\nLargest step: frame {big} ({grids_at(big) or 'no snap'}), region {list(REGIONS)[int(abs(d[big]).argmax())]}, {d[big][int(abs(d[big]).argmax())]:+.2f}")
out = f"{S}/walk-frames"; os.makedirs(out, exist_ok=True)
for i, f in enumerate(files):
    A = Image.open(f).convert("RGB"); W, H = A.size
    img = Image.new("RGB", (W, H + 44)); img.paste(A, (0, 44)); dr = ImageDraw.Draw(img)
    dr.text((6, 4), caption, fill=(255, 255, 255))
    tags = [f"{w} m grid snaps" for w, s in snaps.items() if i in s]
    dr.text((6, 24), f"frame {i:03d}   main   {'  '.join(tags)}", fill=(255, 255, 0) if tags else (255, 255, 255))
    for (rx, ry, rw, rh) in REGIONS.values():
        dr.rectangle((rx, ry + 44, rx + rw, ry + rh + 44), outline=(0, 160, 255))
    img.save(f"{out}/{i:06d}.png")
a, b = Image.open(f"{out}/{big - 1:06d}.png"), Image.open(f"{out}/{big:06d}.png")
pair = Image.new("RGB", (a.width * 2 + 8, a.height)); pair.paste(a, (0, 0)); pair.paste(b, (a.width + 8, 0))
pair.save(f"{S}/largest-step-{big - 1}-{big}.jpg", quality=90)
