# viewblind.py <bin> <png> <out> x0 y0 x1 y1 (still coords): still crop and blind crop side by side at 3x, grid every 20 still px
import sys, numpy as np
from PIL import Image, ImageDraw
b, p, out = sys.argv[1:4]; x0, y0, x1, y1 = map(int, sys.argv[4:8])
a = np.fromfile(b, dtype=np.float32).reshape(-1, 4); w, h = int(a[0, 2]), int(a[0, 3]); a = a[:w*h].reshape(h, w, 4)
bl = np.where(a[..., 1] > 0.5, np.clip(a[..., 0], 0, 1), 0.0)
st = Image.open(p).convert('RGB'); W, H = st.size
bi = Image.fromarray((bl*255).astype(np.uint8)).resize((W, H), Image.NEAREST).convert('RGB')
k = 3
tiles = []
for im in (st, bi):
    c = im.crop((x0, y0, x1, y1)).resize(((x1-x0)*k, (y1-y0)*k), Image.NEAREST); d = ImageDraw.Draw(c)
    for x in range((x0//20+1)*20, x1, 20): d.line([((x-x0)*k, 0), ((x-x0)*k, 8)], fill=(0,255,255)); d.text(((x-x0)*k+2, 0), str(x), fill=(0,255,255))
    for y in range((y0//20+1)*20, y1, 20): d.line([(0, (y-y0)*k), (8, (y-y0)*k)], fill=(0,255,255)); d.text((2, (y-y0)*k+2), str(y), fill=(0,255,255))
    tiles.append(c)
sheet = Image.new('RGB', (tiles[0].width*2+8, tiles[0].height), (255,255,255)); sheet.paste(tiles[0], (0,0)); sheet.paste(tiles[1], (tiles[0].width+8, 0)); sheet.save(out)
edges = (np.abs(np.diff(bl, axis=0)) > 0.5).sum() + (np.abs(np.diff(bl, axis=1)) > 0.5).sum()
sx, sy = w / W, h / H
r = bl[int(y0*sy):int(y1*sy), int(x0*sx):int(x1*sx)]
re = (np.abs(np.diff(r, axis=0)) > 0.5).sum() + (np.abs(np.diff(r, axis=1)) > 0.5).sum()
print(f"blind map {w}x{h}; whole: blind>1/2 {(bl>0.5).sum()} hard edges {edges}; crop: blind>1/2 {(r>0.5).sum()} hard edges {re}")
