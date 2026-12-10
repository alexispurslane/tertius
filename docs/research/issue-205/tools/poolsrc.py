# poolsrc.py: what lights the exit cabin's three near-floor patches in the path trace. For pixels in each patch, cosine-
# weighted rays about the pixel's normal, traced with the full path ('prad'); each ray's radiance is split by its first
# hit: a miss (the sky through the window) or far (> 1000 m), a surface outside the light volume's box, or a surface inside
# it, grouped by the hit point rounded to 0.5 m. E/pi = mean radiance over cosine-weighted rays.
import sys, os, numpy as np; sys.path.insert(0, os.getcwd())
from bline import *
sc = 'cabin'; d = Dump(sc); v = Volc(f'{PT}/dumpc/i2.0/{sc}'); lo = v.G[2, :3]
PATCH = dict(left=(.05, .80, .17, .95), middle=(.22, .78, .32, .92), right_of_line=(.34, .70, .42, .80))
rng = np.random.default_rng(3); NPIX = 24; NR = 6000
print('camera at the origin; box', np.round(lo, 2), 'to', np.round(lo + 18, 2))
for name, (x0, y0, x1, y1) in PATCH.items():
    ys = rng.integers(int(y0 * H), int(y1 * H), NPIX); xs = rng.integers(int(x0 * W), int(x1 * W), NPIX)
    ok = d.dist[ys, xs] > 0; ys, xs = ys[ok], xs[ok]
    P = d.ray[ys, xs] * d.dist[ys, xs][:, None]; N = d.n[ys, xs]
    pts = []; 
    for p, n in zip(P, N):
        u = rng.random((NR, 2)); r = np.sqrt(u[:, 0]); ph = 2 * np.pi * u[:, 1]
        t = np.cross(n, [0, 1, 0] if abs(n[1]) < .9 else [1, 0, 0]); t /= np.linalg.norm(t); b = np.cross(n, t)
        q = (r * np.cos(ph))[:, None] * t + (r * np.sin(ph))[:, None] * b + np.sqrt(1 - u[:, 0])[:, None] * n
        pts.append(np.concatenate([np.repeat((p + 0.01 * n)[None], NR, 0), q], 1))
    pts = np.concatenate(pts); f = trace(sc, 'prad', pts, 'ps', 8).reshape(-1, 5); rd = trace(sc, 'rad', pts, 'pr', 8).reshape(-1, 5)
    L = f[:, 0]; x = f[:, 2:]; hit = f[:, 1] > 0; far = hit & (np.linalg.norm(x, axis=1) > 1000); out = hit & ~far & ~((x >= lo) & (x < lo + 18)).all(1)
    inside = hit & ~far & ~out; tot = L.mean()
    print(f'\n== {name}: {len(P)} pixels, mean floor point {np.round(P.mean(0), 2)}, normal {np.round(N.mean(0), 2)}; E/pi {tot:.4f}')
    print(f'   miss (sky) {L[~hit].sum() / len(L) / tot:.3f}, far {L[far].sum() / len(L) / tot:.3f}, surface outside the box {L[out].sum() / len(L) / tot:.3f}, surface inside {L[inside].sum() / len(L) / tot:.3f}')
    print(f'   of the inside part: first surface lit directly ("rad" at the hit) carries {rd[inside, 0].sum() / max(L[inside].sum(), 1e-9):.3f} of it')
    dirs = pts[:, 3:]
    print(f'   outside surfaces: their own direct light ("rad", what the far store holds) carries {rd[out, 0].sum() / max(L[out].sum(), 1e-9):.3f} of their part')
    el = np.degrees(np.arcsin(np.clip(dirs[:, 1], -1, 1)))
    for lab, m in (('outside surfaces', out), ('far', far)):
        if not m.any(): continue
        for a, b in ((-90, 0), (0, 10), (10, 20), (20, 35), (35, 90)):
            mm = m & (el >= a) & (el < b)
            if L[mm].sum() > 0.01 * L.sum(): print(f'     {lab}, rays rising {a} to {b} deg: share {L[mm].sum() / len(L) / tot:.3f}, mean direction {np.round(dirs[mm].mean(0) / np.linalg.norm(dirs[mm].mean(0)), 2)}')
    ko = np.round(x[out] / 2) * 2; ks, inv = np.unique(ko, axis=0, return_inverse=True); so = np.bincount(inv.ravel(), L[out]); sdo = np.bincount(inv.ravel(), rd[out, 0])
    for i in np.argsort(-so)[:6]: print(f'     outside hit near {ks[i]}: share {so[i] / len(L) / tot:.3f}, its direct light {sdo[i] / max(so[i], 1e-9):.2f} of it')
    key = np.round(x[inside] * 2) / 2; ks, inv = np.unique(key, axis=0, return_inverse=True); s = np.bincount(inv.ravel(), L[inside]); sd = np.bincount(inv.ravel(), rd[inside, 0]); n_ = np.bincount(inv.ravel())
    for i in np.argsort(-s)[:4]:
        print(f'   hit near {ks[i]}: share {s[i] / len(L) / tot:.3f}, rays {n_[i]}, direct-at-hit share of it {sd[i] / max(s[i], 1e-9):.2f}')
