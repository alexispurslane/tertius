# footcrop.py <out.png> <r255> <scale> <outline 0|1> <label>=<pose dir> ...: the foot grain test's region, frames 48, 52, 56
# (rows), each label's walked HDR (walk.raw) then its settled HDR (still.raw) (columns), at native exposure 0.5331,
# Reinhard per channel, gamma 2.2. The crop is the bounding box of the test's band (footcheck.py) over all labels, plus
# 4 px. With outline 1, the band's border pixels are drawn in red.
import sys, math, numpy as np
from PIL import Image, ImageDraw, ImageFont
sys.path.insert(0, '/tmp/claude-1000/-home-alexis--t3-worktrees-tertius-t3-79bae27f-e9dde9ea07f5a464/5369ec58-fe9a-43ba-b4b7-9915865e9603/scratchpad/pt268'); import measure, geom
sys.path.insert(0, '/tmp/claude-1000/-home-alexis--t3-worktrees-tertius-t3-79bae27f-e9dde9ea07f5a464/5369ec58-fe9a-43ba-b4b7-9915865e9603/scratchpad/281D2')
H, W = 360, 640
out, r, scale, outline = sys.argv[1], sys.argv[2], int(sys.argv[3]), sys.argv[4] == '1'
font = ImageFont.load_default(size=16)
def col(x, f): return int(round(geom.project([x, -1.5, -8.0], f)[0]))
def band(t, f):
    top = int(math.ceil(geom.project([0, -1.5, -8.0], f)[1])) + 3
    b = np.zeros((H, W), bool)
    for x in range(col(-1.2, f) + 6, col(1.2, f) - 6 + 1):
        c = t[top:, x]; mx = c.max()
        b[top:, x] = (c > 0.15 * mx) & (c < 0.85 * mx)
    return b
labs = [a.split('=', 1) for a in sys.argv[5:]]
rows = []
for f in (48, 52, 56):
    data = []
    for lab, d in labs:
        L = lambda n: measure.load('%s/f%d/r%s/%s' % (d, f, r, n))
        data.append((lab, L('walk.raw'), L('still.raw'), band(measure.lum(L('raymean.raw')), f)))
    ys, xs = np.nonzero(np.logical_or.reduce([b for _, _, _, b in data]))
    x0, x1, y0, y1 = xs.min() - 4, xs.max() + 5, ys.min() - 4, min(ys.max() + 5, H)
    panels = []
    for kind in ('walk', 'still'):
        for lab, w, s, b in data:
            img = w if kind == 'walk' else s
            x = np.clip(img * 0.5331, 0, None); y = (np.clip(x / (1 + x), 0, 1) ** (1 / 2.2) * 255 + .5).astype(np.uint8)
            if outline:
                edge = b & ~(np.roll(b, 1, 0) & np.roll(b, -1, 0) & np.roll(b, 1, 1) & np.roll(b, -1, 1))
                y[edge] = (255, 0, 0)
            y = y[y0:y1, x0:x1]
            im = Image.fromarray(y).resize((y.shape[1] * scale, y.shape[0] * scale), Image.NEAREST)
            t = '%s, %s frame %d' % (lab, 'walk' if kind == 'walk' else 'still after 64', f)
            dr = ImageDraw.Draw(im); dr.rectangle([0, 0, dr.textlength(t, font=font) + 8, 22], fill=(0, 0, 0)); dr.text((4, 2), t, fill=(255, 230, 120), font=font)
            panels.append(im)
    rows.append(panels)
pw = max(p.size[0] for r_ in rows for p in r_); ph = [max(p.size[1] for p in r_) for r_ in rows]
n = len(rows[0])
sheet = Image.new('RGB', (n * pw + (n - 1) * 4, sum(ph) + 4 * (len(rows) - 1)), (60, 60, 60))
yy = 0
for r_, h in zip(rows, ph):
    for i, p in enumerate(r_): sheet.paste(p, (i * (pw + 4), yy))
    yy += h + 4
sheet.save(out); print(out, sheet.size, 'crop rows/cols per frame printed above')
