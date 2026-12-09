# diagcrop.py <map bin> <still png> <out> <kind: blind|light> x0 y0 x1 y1 [col:x:y0:y1 ...] (render pixels for columns)
# Still crop, then the map (blind weight, or the volume's diffuse light with gamma), at 3x; columns drawn in cyan.
import sys, numpy as np
sys.path.insert(0, sys.argv[0].rsplit('/', 1)[0])
import maps
from PIL import Image, ImageDraw
b, p, out, kind = sys.argv[1:5]; x0, y0, x1, y1 = map(int, sys.argv[5:9]); cols = [tuple(map(int, c.split(':')[1:])) for c in sys.argv[9:]]
st = Image.open(p).convert('RGB'); W, H = st.size; sx = 848 / W
bl, lu, tr = maps.load_map(b, 848, 477)
if kind == 'blind':
    m = bl
else:
    r = lu[int(y0*sx):int(y1*sx), int(x0*sx):int(x1*sx)]; m = np.clip(lu / np.percentile(r[r > 0], 99), 0, 1) ** (1/2.2)
mi = Image.fromarray((m * 255).astype(np.uint8)).resize((W, H), Image.NEAREST).convert('RGB')
k = 3; tiles = []
for im in (st, mi):
    c = im.crop((x0, y0, x1, y1)).resize(((x1-x0)*k, (y1-y0)*k), Image.NEAREST); d = ImageDraw.Draw(c)
    for (cx, cy0, cy1) in cols:
        X = (cx / sx - x0) * k; d.line([(X, (cy0/sx - y0)*k), (X, (cy1/sx - y0)*k)], fill=(0, 220, 255), width=2)
    tiles.append(c)
sheet = Image.new('RGB', (tiles[0].width*2 + 8, tiles[0].height), (255,255,255)); sheet.paste(tiles[0], (0,0)); sheet.paste(tiles[1], (tiles[0].width+8, 0)); sheet.save(out)
