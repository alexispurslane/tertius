# ac1.py <out dir> <scene> <column fraction> <name=prefix ...>: indirect diffuse (composited, m11 r) and its field part
# (m12 g) along a column, per bin of Chebyshev distance (m13 b * 32), scene luminance.
import sys, numpy as np
sys.path.insert(0, '/home/alexis/.t3/worktrees/tertius/t3-0501dcef-16085d93cd1a6274/docs/research/issue-189/tools')
from readout import decode
O, scene, xf = sys.argv[1], sys.argv[2], float(sys.argv[3])
E = lambda v: 2 ** ((v - 0.5) * 16)
res = {}
for a in sys.argv[4:]:
    n, p = a.split('=', 1)
    m = {k: decode(f'{p}-m{k}.png') for k in (11, 12, 13)}
    h, w = m[11].shape[:2]; x0 = int(xf * w); cols = slice(x0 - 8, x0 + 8)
    bins = {}
    for y in range(h - 1, int(0.42 * h), -1):
        b = round(float(np.median(m[13][y, cols, 2]) * 32) * 4) / 4
        bins.setdefault(b, []).append((float(np.median(E(m[11][y, cols, 0]))), float(np.median(E(m[12][y, cols, 1])))))
    res[n] = {b: (np.median([v[0] for v in r]), np.median([v[1] for v in r])) for b, r in bins.items()}
allb = sorted(set().union(*[set(r) for r in res.values()]))
print(scene, 'column', xf, '| cheb | ' + ' | '.join(f'{n} ind.diffuse (field)' for n in res) + ' |')
for b in allb:
    if 4.0 <= b <= 10.0:
        print(f'| {b:5.2f} | ' + ' | '.join(f'{r[b][0]:.4f} ({r[b][1]:.4f})' if b in r else '-' for r in res.values()) + ' |')
for n, r in res.items():
    v = lambda lo, hi, i: np.median([r[b][i] for b in r if lo <= b <= hi])
    print(f'{n}: inside 6.0-6.25 m {v(6.0, 6.25, 0):.4f}, past 8.0-8.25 m {v(8.0, 8.25, 0):.4f}, x{v(8.0, 8.25, 0) / v(6.0, 6.25, 0):.3f}')
