# events.py <bin>: for each column, the rows where the luma's step or slope changes, with the cause: a 1 m cell border
# (base change), a corner share change, or a level weight change.
import sys, numpy as np
a = np.fromfile(sys.argv[1], dtype=np.float32).reshape(-1, 4)
HEAD, LH, CR = 4, 3, 2; LR = LH + 8 * CR; SR = HEAD + 3 * LR
pts = [(x, y) for x in (330, 400, 480, 540) for y in range(320, 477)]
def rec(i):
    r = a[i * SR:(i + 1) * SR]
    if r[0, 3] < 0: return None
    d = r[2]; luma = 0.2126 * d[0] + 0.7152 * d[1] + 0.0722 * d[2]
    lv = []
    for L in range(3):
        b = r[HEAD + L * LR:]
        lv.append(dict(sh=b[0, 0], so=b[0, 1], sb=b[0, 2], w=b[1, :2].copy(), base=int(b[2, 3]),
                       own=b[LH + 2 * np.arange(8), 2].copy(), wt=b[LH + 2 * np.arange(8), 0].copy(), fr=b[LH + 2 * np.arange(8), 1].copy()))
    return luma, lv, r[0, :3].copy()
for X in (330, 400, 480, 540):
    idx = [i for i, (x, y) in enumerate(pts) if x == X]
    rs = [rec(i) for i in idx]
    for k in range(2, len(idx)):
        if rs[k] is None or rs[k-1] is None or rs[k-2] is None: continue
        l0, l1, l2 = rs[k-2][0], rs[k-1][0], rs[k][0]
        s1, s2 = (l1 - l0) / max(l1, 1e-6), (l2 - l1) / max(l2, 1e-6)
        if abs(s2 - s1) < 0.015: continue
        causes = []
        for L in range(3):
            A, B = rs[k-1][1][L], rs[k][1][L]
            if B['w'].sum() + A['w'].sum() < 1e-3: continue
            if A['base'] != B['base']: causes.append(f'L{L} cell border')
            dsh = np.abs(A['own'] - B['own']) * np.maximum(A['wt'], B['wt'])
            if dsh.max() > 0.003: causes.append(f'L{L} share c{dsh.argmax()} {A["own"][dsh.argmax()]:.2f}->{B["own"][dsh.argmax()]:.2f} (w{B["wt"][dsh.argmax()]:.2f})')
            if (A['fr'] != B['fr']).any(): causes.append(f'L{L} front set')
            if abs(A['w'].sum() - B['w'].sum()) > 0.01: causes.append(f'L{L} weight {A["w"].sum():.2f}->{B["w"].sum():.2f}')
        print(f'{X},{idx[k]-idx[0]+320} luma {l2:.4f} slope {s1*100:+.1f}% -> {s2*100:+.1f}%  dist {np.linalg.norm(rs[k][2]-rs[k-1][2])*1000:.0f} mm  ' + '; '.join(causes))
