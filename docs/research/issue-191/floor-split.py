# RESEARCH #191, tool code. # Per bin of Chebyshev distance on the deck floor row (x0 = 0.47 of the width, rows from the bottom up to 0.42 of the
# height): the composite's terms in scene units (luminance), from the split readout.   split.py <sp dir> <dk dir>
import sys, numpy as np
from PIL import Image
sys.path.insert(0, '/home/alexis/.t3/worktrees/tertius/t3-0e566e12-e5b75fa123a57c12/docs/research/issue-189/tools')
from readout import decode, A_IN, A_OUT
sp, dk = sys.argv[1], sys.argv[2]
STOPS = -3.1382258
def fit(v): return (v * (v + 0.0245786) - 0.000090537) / (v * (0.983729 * v + 0.4329510) + 0.238081)
def display(L):  # gray of scene luminance L at held exposure, through ACES fitted: display-linear luminance
    c = np.full(3, L * 2 ** STOPS) @ A_IN.T
    o = np.clip(fit(c) @ A_OUT.T, 0, 1)
    return 0.2126 * o[0] + 0.7152 * o[1] + 0.0722 * o[2]
def lin(c): return np.where(c <= 0.04045, c / 12.92, ((c + 0.055) / 1.055) ** 2.4)
E = lambda v: 2 ** ((v - 0.5) * 16)
for name in ('main', 'branch'):
    m = {k: decode(f'{sp}/deck-{name}-m{k}.png') for k in (10, 11, 12, 13, 14)}
    h, w = m[10].shape[:2]
    x0 = int(0.47 * w); cols = slice(x0 - 8, x0 + 8)
    held = np.asarray(Image.open(f'{dk}/{name}-held.png').convert('RGB'), dtype=np.float64) / 255
    hl = lin(held); held_lin = 0.2126 * hl[..., 0] + 0.7152 * hl[..., 1] + 0.0722 * hl[..., 2]
    assert held.shape[:2] == (h, w), (held.shape, h, w)
    rows = {}
    for y in range(h - 1, int(0.42 * h), -1):
        cheb = float(np.median(m[13][y, cols, 2]) * 32)
        b = round(cheb * 4) / 4
        if b not in (6.0, 6.25, 8.0, 8.25):
            continue
        g = lambda k, ch: m[k][y, cols, ch]
        d = dict(dd=E(g(10, 0)), ds=E(g(10, 1)), tot=E(g(10, 2)), idf=E(g(11, 0)), isp=E(g(11, 1)), em=E(g(11, 2)),
                 rd=E(g(12, 0)), fd=E(g(12, 1)), open=g(12, 2), rb=E(g(13, 0)), fb=E(g(13, 1)), share=g(14, 0),
                 cs=E(g(14, 1)), held=held_lin[y, cols])
        rows.setdefault('in' if b < 7 else 'out', []).append({k: float(np.median(v)) for k, v in d.items()})
    print(name, {k: len(v) for k, v in rows.items()})
    res = {}
    for side in ('in', 'out'):
        r = {k: float(np.median([d[k] for d in rows[side]])) for k in rows[side][0]}
        r['sum'] = r['dd'] + r['ds'] + r['idf'] + r['isp'] + r['em']
        r['disp'] = display(r['tot'])
        res[side] = r
    keys = [('dd', 'direct diffuse'), ('ds', 'direct specular'), ('idf', 'indirect diffuse (composited)'),
            ('rd', '  recomputed, before contact'), ('fd', '  field part'), ('open', '  contact open share'),
            ('isp', 'indirect specular (composited)'), ('cs', '  from the cache'), ('rb', '  broad recomputed'),
            ('fb', '  field part'), ('share', '  glossy share'), ('em', 'emission'), ('sum', 'sum of terms'),
            ('tot', 'composite total'), ('disp', 'total through ACES at held'), ('held', 'held image, display-linear')]
    for k, label in keys:
        a, b = res['in'][k], res['out'][k]
        print(f"  {label:34s} {a:10.5f} {b:10.5f}  x{b / a if a > 1e-9 else float('nan'):6.3f}  diff {b - a:+.5f}")
