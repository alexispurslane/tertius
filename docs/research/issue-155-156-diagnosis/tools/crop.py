# crop.py <out.png> <scale> <x0> <y0> <x1> <y1> <img>...: crops of the images side by side, scaled, with a grid every 20 px of the source and its labels.
import sys
from PIL import Image, ImageDraw
out, k = sys.argv[1], int(sys.argv[2]); x0, y0, x1, y1 = map(int, sys.argv[3:7]); imgs = sys.argv[7:]
tiles = []
for p in imgs:
    im = Image.open(p).convert('RGB')
    c = im.crop((x0, y0, x1, y1)).resize(((x1 - x0) * k, (y1 - y0) * k), Image.NEAREST)
    d = ImageDraw.Draw(c)
    for x in range((x0 // 20 + 1) * 20, x1, 20):
        d.line([((x - x0) * k, 0), ((x - x0) * k, 6)], fill=(0, 255, 255)); d.text(((x - x0) * k + 2, 0), str(x), fill=(0, 255, 255))
    for y in range((y0 // 20 + 1) * 20, y1, 20):
        d.line([(0, (y - y0) * k), (6, (y - y0) * k)], fill=(0, 255, 255)); d.text((2, (y - y0) * k + 2), str(y), fill=(0, 255, 255))
    tiles.append(c)
W = sum(t.width for t in tiles) + 8 * (len(tiles) - 1); H = max(t.height for t in tiles)
sheet = Image.new('RGB', (W, H), (255, 255, 255)); x = 0
for t in tiles:
    sheet.paste(t, (x, 0)); x += t.width + 8
sheet.save(out)
