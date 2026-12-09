# Tool code (#189): the ground row at tick 540. Along image columns near x0 (fraction of width), from the bottom up to
# row y1, it reads the readout (Chebyshev distance from the box's center, unread share, box flag) and the luma of each
# take in levels of 255. Writes row.json.   row.py <takes> <out> <x0> <y1> scene take...
import sys, json, numpy as np
from PIL import Image
sys.path.insert(0, sys.argv[0].rsplit('/', 1)[0])
from readout import decode
takes, out, x0, y1, scene = sys.argv[1], sys.argv[2], float(sys.argv[3]), float(sys.argv[4]), sys.argv[5]
names = sys.argv[6:]
r = decode(f'{takes}/{scene}-readout.png')
h, w = r.shape[:2]
cols = slice(int(x0 * w) - 8, int(x0 * w) + 8)
rows = range(h - 1, int(y1 * h), -1)
lum = {n: 0.2126 * a[..., 0] + 0.7152 * a[..., 1] + 0.0722 * a[..., 2]
       for n in names for a in [np.asarray(Image.open(f'{takes}/{scene}-{n}.png').convert('RGB'), dtype=np.float64)]}
data = []
for y in rows:
    rr = r[y, cols]
    data.append(dict(y=y, cheb=float(np.median(rr[:, 2]) * 32), unread=float(np.median(rr[:, 0])),
                     inside=float(np.median(rr[:, 1])), **{n: float(lum[n][y, cols].mean()) for n in names}))
json.dump(data, open(f'{out}/row-{scene}.json', 'w'))
for d in data[::max(1, len(data) // 40)]:
    print(f"y {d['y']:4d} cheb {d['cheb']:6.2f} unread {d['unread']:.2f} inside {d['inside']:.2f} " +
          ' '.join(f"{n} {d[n]:6.1f}" for n in names))
