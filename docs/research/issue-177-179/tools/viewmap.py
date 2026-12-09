# viewmap.py <bin> <png> <out> x0 y0 x1 y1 (still coords): still crop, volume diffuse luma (normalized to the crop's
# 99th percentile) and blind weight, at 3x, with a grid every 20 still px.
import sys, numpy as np
sys.path.insert(0, sys.argv[0].rsplit('/', 1)[0])
import maps
from PIL import Image, ImageDraw
b, p, out = sys.argv[1:4]; x0, y0, x1, y1 = map(int, sys.argv[4:8])
st = Image.open(p).convert('RGB'); W, H = st.size
bl, lu, tr = maps.load_map(b, 848, 477)
sx = 848 / W
r = lu[int(y0*sx):int(y1*sx), int(x0*sx):int(x1*sx)]
scale = np.percentile(r[r > 0], 99) if (r > 0).any() else 1
lumg = Image.fromarray((np.clip(lu / scale, 0, 1) ** (1/2.2) * 255).astype(np.uint8)).resize((W, H), Image.NEAREST).convert('RGB')
bli = Image.fromarray((bl * 255).astype(np.uint8)).resize((W, H), Image.NEAREST).convert('RGB')
k = 3; tiles = []
for im in (st, lumg, bli):
    c = im.crop((x0, y0, x1, y1)).resize(((x1-x0)*k, (y1-y0)*k), Image.NEAREST); d = ImageDraw.Draw(c)
    for x in range((x0//20+1)*20, x1, 20): d.line([((x-x0)*k, 0), ((x-x0)*k, 8)], fill=(0,255,255)); d.text(((x-x0)*k+2, 0), str(x), fill=(0,255,255))
    for y in range((y0//20+1)*20, y1, 20): d.line([(0, (y-y0)*k), (8, (y-y0)*k)], fill=(0,255,255)); d.text((2, (y-y0)*k+2), str(y), fill=(0,255,255))
    tiles.append(c)
sheet = Image.new('RGB', (sum(t.width for t in tiles) + 16, tiles[0].height), (255,255,255)); x = 0
for t in tiles: sheet.paste(t, (x, 0)); x += t.width + 8
sheet.save(out)
print('crop rel edges', maps.rel_edges(r, tr[int(y0*sx):int(y1*sx), int(x0*sx):int(x1*sx)]), 'scale', scale)
