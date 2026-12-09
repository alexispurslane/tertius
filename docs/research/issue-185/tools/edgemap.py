# edgemap.py <bin>: open-floor hard edges above 3% of the floor's p99, binned in 40 px tiles (row, col: count).
import sys, numpy as np
from scipy.ndimage import binary_dilation
sys.path.insert(0, sys.argv[0].rsplit('/', 1)[0])
from floor import load
v, blind, code = load(sys.argv[1]); floor = code == 4; p99 = np.percentile(v[floor], 99)
H, W = v.shape
person = (code != 4) & (np.arange(W)[None, :] > 380) & (np.arange(W)[None, :] < 470) & (np.arange(H)[:, None] > 230)
near = binary_dilation(person, iterations=24); ok = floor & ~near
hits = np.zeros((H, W), bool)
for dy, dx in ((0, 1), (1, 0)):
    A = v[:H - dy, :W - dx]; B = v[dy:, dx:]
    f = ok[:H - dy, :W - dx] & ok[dy:, dx:]
    m = np.maximum(A, B); hard = f & (np.abs(A - B) > 0.25 * m) & (m > 0.03 * p99)
    hits[:H - dy, :W - dx] |= hard
ys, xs = np.nonzero(hits); print('open-floor hard edges above 3%:', len(ys))
from collections import Counter
c = Counter(zip(ys // 40 * 40, xs // 40 * 40))
for k, n in sorted(c.items(), key=lambda t: -t[1])[:12]: print(k, n)
