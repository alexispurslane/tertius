# RESEARCH #191, tool code: #91's comparison picture. grid-pictures.py <out.jpg> <panel width> <label>[|<a caption>|<b caption>]=<a.png>,<b.png> ...
# One row per pair: a (18 cells by default) | b (22 cells) | the luma difference (b - a) x 8, green brighter and red darker, with #91's
# regions outlined on the difference only.
import sys, numpy as np
from PIL import Image, ImageDraw
out, pw = sys.argv[1], int(sys.argv[2])
REGIONS = [(0, .05, .2, .4), (.8, .05, 1, .4), (.3, .7, .7, 1)]
luma = lambda x: 0.2126 * x[..., 0] + 0.7152 * x[..., 1] + 0.0722 * x[..., 2]
rows = []
for arg in sys.argv[3:]:
    label, pair = arg.split('=', 1)
    label, cap_a, cap_b = (label.split('|') + ['18 cells', '22 cells'])[:3]
    a, b = (Image.open(p).convert('RGB') for p in pair.split(','))
    d = luma(np.asarray(b, dtype=np.float64)) - luma(np.asarray(a, dtype=np.float64))
    diff = np.zeros(d.shape + (3,))
    diff[..., 0] = np.clip(-8 * d, 0, 255)
    diff[..., 1] = np.clip(8 * d, 0, 255)
    D = Image.fromarray(diff.astype(np.uint8))
    h, w = d.shape
    dr = ImageDraw.Draw(D)
    for x0, y0, x1, y1 in REGIONS:
        dr.rectangle([x0 * w, y0 * h, x1 * w - 1, y1 * h - 1], outline=(160, 160, 160), width=max(1, w // 640))
    ph = round(h * pw / w)
    row = Image.new('RGB', (3 * pw, ph + 22), (20, 20, 20))
    for i, (img, cap) in enumerate([(a, cap_a), (b, cap_b), (D, 'difference x8 (green brighter, red darker)')]):
        row.paste(img.resize((pw, ph), Image.LANCZOS), (i * pw, 22))
        ImageDraw.Draw(row).text((i * pw + 6, 5), f'{label}: {cap}', fill=(230, 230, 230))
    rows.append(row)
canvas = Image.new('RGB', (rows[0].width, sum(r.height for r in rows)))
y = 0
for r in rows:
    canvas.paste(r, (0, y)); y += r.height
canvas.save(out, quality=90)
