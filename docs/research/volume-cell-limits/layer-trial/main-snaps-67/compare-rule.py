"""Research tool code of #47: the layer rule's corridor walk with the fixed shuttle against main's walk of #67. Per
region: the changes at the snap frames 97, 107, 117, 127 and 132, the largest rule-minus-main change over all frame
pairs, and the rule minus main of the means at frames 96, 106, 116 and 118. It writes the side-by-side frames, main
left, into walk-pairs/ and the pair of frames 116 and 117. usage: compare-rule.py <caption>"""
import glob, os, sys
import numpy as np
from PIL import Image, ImageDraw
caption = sys.argv[1]
S = os.path.dirname(os.path.abspath(__file__))
z = np.load(f"{S}/walk-means.npz", allow_pickle=True); m = z["main"]; names = list(z["regions"])
REGIONS = {"dark canopy": (1100, 150, 150, 100), "overhead panel": (770, 65, 120, 130), "left wall": (20, 350, 200, 150),
           "cabin floor": (700, 600, 200, 80), "console beside the display": (852, 515, 30, 25), "right wall": (980, 560, 70, 140)}
assert list(REGIONS) == names
mf, rf = sorted(glob.glob(f"{S}/walk/cockpit-*.png")), sorted(glob.glob(f"{S}/walk-rule/cockpit-*.png"))
assert len(mf) == len(rf) == 180
r = np.zeros_like(m)
for i, f in enumerate(rf):
    x = np.asarray(Image.open(f).convert("RGB"), dtype=np.float64)[..., 0]
    for j, (rx, ry, rw, rh) in enumerate(REGIONS.values()):
        r[i, j] = x[ry:ry + rh, rx:rx + rw].mean()
np.savez(f"{S}/walk-rule-means.npz", main=m, rule=r, regions=names)
snaps = {}
for line in open(f"{S}/walk-frames.txt"):
    if line.strip().startswith("snaps of the"):
        w = line.split("the ")[1].split(" m")[0]
        for i in eval(line.split(": ", 1)[1]):
            snaps.setdefault(i[0], []).append(f"{w} m")
dm, dr = np.diff(m, axis=0), np.diff(r, axis=0)
print(caption)
print("1. Change from the frame before at the snap frames: rule / main / rule minus main")
print("| Frame (grids) | " + " | ".join(names) + " |"); print("|---" * (len(names) + 1) + "|")
for i in (97, 107, 117, 127, 132):
    print(f"| {i} ({', '.join(snaps.get(i, ['no snap']))}) | " + " | ".join(f"{dr[i-1, j]:+.2f} / {dm[i-1, j]:+.2f} / {dr[i-1, j]-dm[i-1, j]:+.2f}" for j in range(len(names))) + " |")
dd = dr - dm
print("2. Largest rule-minus-main change over all 179 frame pairs (frame, grids)")
for j, n in enumerate(names):
    k = int(np.argmax(abs(dd[:, j]))); print(f"| {n} | {dd[k, j]:+.2f} ({k + 1}, {', '.join(snaps.get(k + 1, ['no snap']))}) | median abs {np.median(abs(dd[:, j])):.2f} |")
print("3. Rule minus main of the means")
print("| Frame | " + " | ".join(names) + " |"); print("|---" * (len(names) + 1) + "|")
for i in (96, 97, 106, 107, 116, 117, 118):
    print(f"| {i} | " + " | ".join(f"{r[i, j]-m[i, j]:+.2f}" for j in range(len(names))) + " |")
out = f"{S}/walk-pairs"; os.makedirs(out, exist_ok=True)
for i, (a, b) in enumerate(zip(mf, rf)):
    A, B = Image.open(a).convert("RGB"), Image.open(b).convert("RGB"); W, H = A.size
    img = Image.new("RGB", (2 * W + 8, H + 44)); img.paste(A, (0, 44)); img.paste(B, (W + 8, 44)); dr_ = ImageDraw.Draw(img)
    dr_.text((6, 4), caption, fill=(255, 255, 255))
    tags = [f"{g} grid snaps" for g in snaps.get(i, [])]
    dr_.text((6, 24), f"frame {i:03d}   LEFT main   RIGHT layer rule   {'  '.join(tags)}", fill=(255, 255, 0) if tags else (255, 255, 255))
    img.save(f"{out}/{i:06d}.png")
a, b = Image.open(f"{out}/000116.png"), Image.open(f"{out}/000117.png")
p = Image.new("RGB", (a.width, a.height * 2)); p.paste(a, (0, 0)); p.paste(b, (0, a.height))
p.resize((a.width // 2, a.height)).save(f"{S}/rule-frames-116-117.jpg", quality=90)
