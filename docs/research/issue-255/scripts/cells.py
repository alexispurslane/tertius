# cells.py <S/h247> <S/h255> <frame> <variants...>: the ground's reflection on #247's trace cells (sheetU.py) for dumps of
# #255's variants, against the trace.
import sys, numpy as np
H55 = sys.argv[2]; sys.argv = [sys.argv[0], sys.argv[1]] + sys.argv[3:]
exec(open(sys.argv[1] + '/split_lib.py').read()); exec(open(sys.argv[1] + '/rays_lib.py').read())
C = 8; h, w = H // C, W // C
f = int(sys.argv[2]); variants = sys.argv[3:]
def refl(base):
    r = lambda v: np.fromfile(f'{base}/{v}/hdr-{f:03d}.bin', np.float32).reshape(H, W, 4)[..., :3] @ LUM
    return r('full') - r('view1') - r('view2')
shade, g = shaded(f); rng = np.random.default_rng(f)
R = {'#252 (#247 take)': refl(f'{S}/dumpU')}
for v in variants: R[v] = refl(f'{H55}/d/{v}')
cells = []; vals = {k: [] for k in R}; far = []
for cy in range(h):
    for cx in range(w):
        m = shade[cy * C:(cy + 1) * C, cx * C:(cx + 1) * C]
        if m.sum() < 32: continue
        ys, xs = np.nonzero(m); ys, xs = ys + cy * C, xs + cx * C
        for k in R: vals[k].append(R[k][ys, xs].mean())
        rng.choice(len(ys), 4, replace=False); cells.append((cy, cx))
        far.append(np.median(g["dist"][ys, xs]) > 12)
tr = (np.fromfile(f'{S}/pt8/outs-{f}.bin').reshape(-1, 6)[:, :3] @ LUM).reshape(-1, 4).mean(1)
assert len(tr) == len(cells)
far = np.array(far)
for name, sel in [("under the hull, beyond 12 m", far), ("terminal, within 12 m", ~far)]:
    t = tr[sel]
    print(f"{f} {name}: trace {t.mean():.3f} (cells p10 {np.percentile(t, 10):.3f} p90 {np.percentile(t, 90):.3f}) " + " ".join(f"{k} {np.array(vals[k])[sel].mean():.3f} ({np.array(vals[k])[sel].mean() / t.mean():.2f})" for k in R))
