# crops.py <main dir> <fix dir> <pt dir> <out.png>: crops of the lamps' streaks at walk frame 79 and on the still pose,
# main | fix | path trace, for roughness 0.2 (r51) and 0.25 (r64). Display: x / (1 + x) of the HDR, sRGB encoded.
import sys, numpy as np
from PIL import Image, ImageDraw
H, W = 360, 640
main, fix, pt, out = sys.argv[1:5]
def load(p): return np.nan_to_num(np.fromfile(p, dtype=np.float32).reshape(H, W, 4))[..., :3]
def show(a):
    d = a / (1 + a)
    d = np.where(d <= 0.0031308, 12.92 * d, 1.055 * np.power(np.clip(d, 0, 1), 1 / 2.4) - 0.055)
    return (np.clip(d, 0, 1) * 255 + 0.5).astype(np.uint8)
LAMPS = (194, 428)
ROWS = (150, 250)
HALF = 45
Z = 3
tiles = []
labels = []
for r in (51, 64):
    for kind in ('walk', 'still'):
        row = []
        for lamp in LAMPS:
            for name, img in (('main', f'{main}/r{r}/{kind}.raw'), ('fix', f'{fix}/r{r}/{kind}.raw'), ('path trace', f'{pt}/pt-f79-r{r}.raw')):
                a = show(load(img))[ROWS[0]:ROWS[1], lamp - HALF:lamp + HALF]
                row.append(np.kron(a, np.ones((Z, Z, 1), dtype=np.uint8)))
            row.append(np.zeros((row[0].shape[0], 12, 3), np.uint8))
        tiles.append(np.concatenate(row[:-1], 1))
        labels.append(f'roughness {r / 255:.2f}, {"walk frame 79" if kind == "walk" else "still, 256 frames"}: main | fix | path trace, left lamp, then right lamp')
pad = 28
h = sum(t.shape[0] + pad for t in tiles)
w = max(t.shape[1] for t in tiles)
canvas = Image.new('RGB', (w, h), (24, 24, 24))
draw = ImageDraw.Draw(canvas)
y = 0
for t, l in zip(tiles, labels):
    draw.text((6, y + 8), l, fill=(230, 230, 230))
    canvas.paste(Image.fromarray(t), (0, y + pad))
    y += t.shape[0] + pad
canvas.save(out)
