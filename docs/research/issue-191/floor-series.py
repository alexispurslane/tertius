# RESEARCH #191, tool code. # The per-bin series of the composite's terms along the deck floor row.   series.py <sp dir>
import sys, numpy as np
sys.path.insert(0, '/home/alexis/.t3/worktrees/tertius/t3-0e566e12-e5b75fa123a57c12/docs/research/issue-189/tools')
from readout import decode
sp = sys.argv[1]
E = lambda v: 2 ** ((v - 0.5) * 16)
for name in ('main', 'branch'):
    m = {k: decode(f'{sp}/deck-{name}-m{k}.png') for k in (10, 11, 12, 13)}
    h, w = m[10].shape[:2]
    x0 = int(0.47 * w); cols = slice(x0 - 8, x0 + 8)
    bins = {}
    for y in range(h - 1, int(0.42 * h), -1):
        b = round(float(np.median(m[13][y, cols, 2]) * 32) * 4) / 4
        if 4.0 <= b <= 10.0:
            bins.setdefault(b, []).append((E(np.median(m[11][y, cols, 0])), E(np.median(m[11][y, cols, 1])),
                                           E(np.median(m[10][y, cols, 2])), E(np.median(m[12][y, cols, 1])), E(np.median(m[13][y, cols, 1]))))
    print(name, ' cheb   ind.diffuse  ind.specular  total   (field diffuse, field specular)')
    for b in sorted(bins):
        a = np.median(np.array(bins[b]), axis=0)
        print(f'  {b:5.2f}  {a[0]:8.4f}  {a[1]:8.4f}  {a[2]:8.4f}   ({a[3]:.4f}, {a[4]:.4f})')
