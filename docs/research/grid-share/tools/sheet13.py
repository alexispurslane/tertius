# Tool code of #75: the table of the final stills (head against main 22fc1729c, Rec. 709 luminance of the 8-bit sRGB
# captures, levels of 255) and the sheet with main left and the head right. usage: sheet13.py <final dir>
import sys
import numpy as np
from PIL import Image
d = sys.argv[1]
def lum(p): return np.asarray(Image.open(p).convert("RGB")).astype(np.float64) @ np.array([0.2126, 0.7152, 0.0722])
names = ("top left", "top center", "top right", "middle left", "middle center", "middle right", "bottom left",
         "bottom center", "bottom right")
print("| scene | frame signed | frame abs | largest region | its signed mean |")
print("|---|---|---|---|---|")
rows = []
for s in ("corridor", "cockpit", "deck", "hallway"):
    a, b = lum(f"{d}/{s}-main.png"), lum(f"{d}/{s}-head.png")
    x = b - a
    h, w = x.shape
    reg = [x[r * h // 3:(r + 1) * h // 3, c * w // 3:(c + 1) * w // 3].mean() for r in range(3) for c in range(3)]
    k = int(np.argmax(np.abs(reg)))
    print(f"| {s} | {x.mean():+.2f} | {np.abs(x).mean():.2f} | {names[k]} | {reg[k]:+.2f} |")
    rows.append([Image.open(f"{d}/{s}-{t}.png").convert("RGB") for t in ("main", "head")])
W, H = rows[0][0].size
sw, sh = W // 2, H // 2
sheet = Image.new("RGB", (2 * sw, 4 * sh))
for r, pair in enumerate(rows):
    for c, im in enumerate(pair):
        sheet.paste(im.resize((sw, sh)), (c * sw, r * sh))
sheet.save(f"{d}/stills-main22f-left-head-right.jpg", quality=90)
