import numpy as np, sys, math
from PIL import Image, ImageDraw, ImageFont
S, k, out = sys.argv[1], float(sys.argv[2]), sys.argv[3]
crop = sys.argv[4] if len(sys.argv) > 4 else '-'
scale = int(sys.argv[5]) if len(sys.argv) > 5 else 1
def load(f): return np.fromfile(f, np.float32).reshape(360, 640, 4)[..., :3]
panels = [('main 5aa68b372 (engine of cd27886c2), walk frame 79', S+'/main/r26/walk.raw'),
          ('branch head, walk frame 79', S+'/head/r26/walk.raw'),
          ('path trace, 16384 rays per pixel', S+'/pt-r26.raw')]
font = ImageFont.load_default(size=16)
ims = []
for lab, f in panels:
    x = np.clip(load(f) * k, 0, None); y = np.clip(x / (1 + x), 0, 1) ** (1 / 2.2)
    y = (y * 255 + .5).astype(np.uint8)
    if crop != '-':
        x0, y0, x1, y1 = map(int, crop.split(',')); y = y[y0:y1, x0:x1]
    im = Image.fromarray(y).resize((y.shape[1] * scale, y.shape[0] * scale), Image.NEAREST)
    d = ImageDraw.Draw(im); d.rectangle([0, 0, d.textlength(lab, font=font) + 10, 22], fill=(0, 0, 0)); d.text((5, 2), lab, fill=(255, 230, 120), font=font)
    ims.append(im)
w, h = ims[0].size
cap = f'roughness 0.1, noise phase 2, one frozen exposure in all panels: scene radiance x {k:.4f} ({math.log2(k):+.2f} stops), then y = x/(1+x), gamma 1/2.2'
sheet = Image.new('RGB', (3 * w + 8, h + 30), (60, 60, 60))
for i, im in enumerate(ims): sheet.paste(im, (i * (w + 4), 0))
ImageDraw.Draw(sheet).text((6, h + 6), cap, fill=(240, 240, 240), font=font)
sheet.save(out); print(out, sheet.size)
