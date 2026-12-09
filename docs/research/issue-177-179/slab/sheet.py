# sheet.py <scene> x0 y0 x1 y1 <out> <tag>...: per tag a column: still crop over blind map crop (white = blind), at 2x.
import sys, numpy as np
sys.path.insert(0, sys.argv[0].rsplit('/', 1)[0])
import maps
from PIL import Image, ImageDraw
S = sys.argv[0].rsplit('/', 1)[0] + '/ds'
scene = sys.argv[1]; x0, y0, x1, y1 = map(int, sys.argv[2:6]); out = sys.argv[6]; tags = sys.argv[7:]
k = 2; cols = []
for tag in tags:
    st = Image.open(f'{S}/{tag}-{scene}.png').convert('RGB'); W, H = st.size
    a = np.fromfile(f'{S}/{tag}-{scene}.bin', dtype=np.float32).reshape(-1, 4); w = int(a[0, 3]); h = round(H * w / W)
    bl, lu, tr = maps.load_map(f'{S}/{tag}-{scene}.bin', w, h)
    bi = Image.fromarray((bl * 255).astype(np.uint8)).resize((W, H), Image.NEAREST).convert('RGB')
    c = [im.crop((x0, y0, x1, y1)).resize(((x1 - x0) * k, (y1 - y0) * k), Image.NEAREST) for im in (st, bi)]
    col = Image.new('RGB', (c[0].width, c[0].height * 2 + 6), (255, 255, 255)); col.paste(c[0], (0, 0)); col.paste(c[1], (0, c[0].height + 6))
    ImageDraw.Draw(col).text((4, 4), tag, fill=(255, 255, 0)); cols.append(col)
sheet = Image.new('RGB', (sum(c.width for c in cols) + 6 * (len(cols) - 1), cols[0].height), (255, 255, 255)); x = 0
for c in cols: sheet.paste(c, (x, 0)); x += c.width + 6
sheet.save(out)
