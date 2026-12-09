# Tool code (#189): the far light that enters each scene, C − B, in levels of Rec. 709 luma at main's settled exposure.
#   leak.py <takes> <out> scene[:x0,y0,x1,y1:name;...] ...
# A is main, B the field alone (far store clipped, border dark, map dropped, gray share 1), C is B with the border on.
import sys, json
import numpy as np
from PIL import Image
takes, out = sys.argv[1], sys.argv[2]
def luma(path):
    a = np.asarray(Image.open(path).convert('RGB'), dtype=np.float64)
    return 0.2126 * a[..., 0] + 0.7152 * a[..., 1] + 0.0722 * a[..., 2], a
rows = []
for spec in sys.argv[3:]:
    scene, _, regs = spec.partition(':')
    la, ia = luma(f'{takes}/{scene}-A.png'); lb, ib = luma(f'{takes}/{scene}-B.png'); lc, ic = luma(f'{takes}/{scene}-C.png')
    d = lc - lb
    regions = {'frame': (0, 0, 1, 1)}
    for r in filter(None, regs.split(';')):
        box, name = r.rsplit(':', 1)
        regions[name] = tuple(float(v) for v in box.split(','))
    h, w = d.shape
    for name, (x0, y0, x1, y1) in regions.items():
        sl = (slice(int(y0 * h), int(y1 * h)), slice(int(x0 * w), int(x1 * w)))
        rows.append(dict(scene=scene, region=name, main=la[sl].mean(), field=lb[sl].mean(), leak=d[sl].mean(),
                         leak_p99=float(np.percentile(d[sl], 99)), leak_max=float(d[sl].max()),
                         over2=int((d[sl] > 2).sum())))
    heat = np.clip(np.abs(ic - ib).max(axis=2) * 8, 0, 255).astype(np.uint8)
    sheet = Image.new('RGB', (w, h // 2))
    sheet.paste(Image.fromarray(ia.astype(np.uint8)).resize((w // 2, h // 2)), (0, 0))
    sheet.paste(Image.fromarray(heat).convert('RGB').resize((w // 2, h // 2)), (w // 2, 0))
    sheet.save(f'{out}/leak-{scene}.jpg', quality=85)
json.dump(rows, open(f'{out}/leak.json', 'w'), indent=1)
for r in rows:
    print(f"{r['scene']:11s} {r['region']:12s} main {r['main']:6.1f} field {r['field']:6.1f} leak {r['leak']:6.2f} p99 {r['leak_p99']:6.2f} max {r['leak_max']:6.1f} >2: {r['over2']}")
