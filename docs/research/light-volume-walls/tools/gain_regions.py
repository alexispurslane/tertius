"""Research tool code of #47: the gain pairs (main's own build beside the branch's head, one fixed exposure). For one
scene: the mean of each take's frames, each region's mean in 8-bit sRGB levels (R, G, B) on main and the branch's change,
and a picture of frame <n> as a pair (main left) with the regions drawn and a caption, plus a map of the change of the
means (luma; gray 128 = no change, 1 level = 4 gray steps).
usage: gain_regions.py <scene> <main folder> <branch folder> <frame> <caption>"""
import sys, glob, os
import numpy as np
from PIL import Image, ImageDraw, ImageFont

REGIONS = {
    "deck": {"left hull wall, low": (30, 330, 200, 180), "dark right wall": (1060, 190, 200, 230),
             "lit right wall": (885, 230, 175, 190), "far ceiling over the door": (410, 40, 360, 120),
             "floor in front": (130, 540, 255, 165)},
    "floor": {"left wall, top band": (0, 40, 385, 210), "right wall, top band": (900, 40, 330, 210),
              "room beyond the door": (425, 75, 420, 205), "left wall, low": (0, 300, 385, 270)},
}
scene, main, head, frame, caption = sys.argv[1], sys.argv[2], sys.argv[3], int(sys.argv[4]), sys.argv[5]
name = {"deck": "unbelt", "floor": "floor"}[scene]


def mean(folder):
    files = sorted(glob.glob(f"{folder}/{name}-*.png"))
    return sum(np.asarray(Image.open(f).convert("RGB"), dtype=np.float64) for f in files) / len(files), len(files)


def region(img, r):
    x, y, w, h = r
    return img[y:y + h, x:x + w].reshape(-1, 3).mean(0)


a, na = mean(main); b, nb = mean(head)
print(f"{scene}: main {main} ({na} frames), branch {head} ({nb} frames)")
print("| Region | main | branch - main |")
print("|---|---|---|")
for k, r in list(REGIONS[scene].items()) + [("whole frame", (0, 0, a.shape[1], a.shape[0]))]:
    m, d = region(a, r), region(b, r) - region(a, r)
    print(f"| {k} | ({m[0]:.1f}, {m[1]:.1f}, {m[2]:.1f}) | ({d[0]:+.1f}, {d[1]:+.1f}, {d[2]:+.1f}) |")
luma = np.array([0.2126, 0.7152, 0.0722])
Image.fromarray(np.clip(128 + 4 * ((b - a) @ luma), 0, 255).astype(np.uint8)).save(f"{os.path.dirname(head)}/{scene}-change.png")
fa = Image.open(f"{main}/{name}-{frame:06d}.png").convert("RGB"); fb = Image.open(f"{head}/{name}-{frame:06d}.png").convert("RGB")
W, H = fa.size; img = Image.new("RGB", (2 * W + 8, H + 40)); img.paste(fa, (0, 40)); img.paste(fb, (W + 8, 40))
d = ImageDraw.Draw(img)
try: font = ImageFont.truetype("/System/Library/Fonts/Helvetica.ttc", 18)
except Exception: font = ImageFont.load_default()
d.text((8, 10), caption, fill=(255, 255, 255), font=font)
for i, (k, (x, y, w, h)) in enumerate(REGIONS[scene].items()):
    for off in (0, W + 8):
        d.rectangle([x + off, y + 40, x + off + w, y + 40 + h], outline=(255, 220, 0), width=2)
        d.text((x + off + 4, y + 44), str(i + 1), fill=(255, 220, 0), font=font)
img.save(f"{os.path.dirname(head)}/{scene}-pair-{frame}.jpg", quality=90)
