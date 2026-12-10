# Tool code (#191, criterion 1): the indirect diffuse light along a row in floor-series.py's bins (0.25 m of the distance from
# the outer grid's middle), from split-readout.py's modes 11 and 13 (coarse) and fine-readout.py's mode 21 (fine).
#   rows.py <takes dir> <out dir>
import os, sys, json, numpy as np
HERE = os.path.dirname(os.path.abspath(__file__))
sys.path[:0] = [HERE, HERE + '/../../../issue-189/tools']
from refpts import codes, dec, F
from readout import decode
E = lambda v: 2 ** ((v - 0.5) * 16)
d, out = sys.argv[1], sys.argv[2]
res = {}
for scene, x0, y1, c1 in [('deck', 0.47, 0.42, -1.4), ('handoff540', 0.2, 0.33, 0.2)]:
    res[scene] = {}
    for name in ('main', 'head'):
        m11, m13, m21 = decode(f'{d}/{scene}-{name}-m11.png'), decode(f'{d}/{scene}-{name}-m13.png'), codes(f'{d}/{scene}-{name}-m21.png')
        h, w = m21.shape[:2]; cols = slice(int(x0 * w) - 8, int(x0 * w) + 8)
        coarse, fine = {}, {}
        for y in range(h - 1, int(y1 * h), -1):
            b = round(float(np.median(m13[y, cols, 2]) * 32) * 4) / 4
            coarse.setdefault(b, []).append(E(np.median(m11[y, cols, 0])))
            v = dec(m21[y, cols].mean(0))
            fine.setdefault(round(v[2] * 16 * 4) / 4, []).append((F(v[0], c1), F(v[1], 3.0)))
        res[scene][name] = {b: (float(np.median(coarse.get(b, [np.nan]))), *np.exp(np.log(np.array(fine[b])).mean(0)).tolist(), len(fine[b]))
                            for b in sorted(fine) if 3.5 <= b <= 10}
    print(scene, '  m | coarse main head | fine main head | without the paint main head | rows')
    for b in res[scene]['main']:
        m, n = res[scene]['main'][b], res[scene]['head'].get(b, (np.nan,) * 4)
        if 4 <= b <= 9: print(f'  {b:5.2f} | {m[0]:.3f} {n[0]:.3f} | {m[1]:.4f} {n[1]:.4f} | {m[2]:.3f} {n[2]:.3f} | {m[3]} {n[3]}')
    for name in ('main', 'head'):
        s = res[scene][name]
        for k, lab in ((0, 'coarse'), (1, 'fine'), (2, 'without the paint')):
            for lo, hi in ((4, 9), (5, 8)):
                ch = [(s[b + 0.5][k] / s[b][k] - 1, s[b + 0.5][k] - s[b][k], b) for b in s if lo <= b and b + 0.5 <= hi and b + 0.5 in s]
                r = max(ch, key=lambda c: abs(np.log1p(c[0]))); a = max(ch, key=lambda c: abs(c[1]))
                print(f'  {name} {lab} {lo}-{hi} m: largest over 0.5 m {100 * r[0]:+.1f}% from {r[2]} m; absolute {a[1]:+.4f} from {a[2]} m; {hi} m over {lo} m {s[hi][k] / s[lo][k]:.3f}')
json.dump(res, open(out + '/rows.json', 'w'))
