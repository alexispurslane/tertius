# edgemag.py <bin>...: the floor's hard edges by the larger value's share of the floor's 99th percentile.
import sys, numpy as np
sys.path.insert(0, sys.argv[0].rsplit('/', 1)[0])
from floor import load
for b in sys.argv[1:]:
    v, blind, code = load(b); floor = code == 4; p99 = np.percentile(v[floor], 99)
    H, W = v.shape; ms = []
    for dy, dx in ((0, 1), (1, 0)):
        A = v[:H - dy, :W - dx]; B = v[dy:, dx:]
        f = floor[:H - dy, :W - dx] & floor[dy:, dx:]
        m = np.maximum(A, B); hard = f & (np.abs(A - B) > 0.25 * m) & (m > 0)
        ms.append(m[hard] / p99)
    ms = np.concatenate(ms)
    print(b.rsplit('/', 1)[1], 'p99', f'{p99:.4f}', 'hard', len(ms), ' above 1%:', (ms > 0.01).sum(), ' above 3%:', (ms > 0.03).sum(), ' above 10%:', (ms > 0.1).sum())
