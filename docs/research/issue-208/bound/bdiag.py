# bdiag.py <scene> <cell>: the surfaces that end a cell's lost lines in today's read, and what the deep store does with them.
# The lines and their weights are those of bound.py's straight read (512 lines of each cone, the cell's up cosine, lines that see out).
import sys, os, numpy as np
cell = int(sys.argv[2]); src = open('bound.py').read().split('res = {}')[0]; exec(src)
p = v.points(2)[cell] + lo; nrm = np.array([0, 1., 0]); CONE512 = np.load(f'{PT}/cones.npy')[:, :512]
W2 = CONE512.reshape(-1, 3); e = exitT(p[None], W2, lo, 18.); X2 = p[None] + W2 * e[:, None]
hit = trace(sc, 'hit', np.concatenate([np.repeat(p[None], len(W2), 0), W2], 1), 'bst', 1).reshape(-1, 7)
sees = (hit[:, 0] == 0) | ~((hit[:, 1:4] >= lo) & (hit[:, 1:4] < lo + 18)).all(1)
wl = (np.repeat(W_, 512) / 512) * np.maximum(W2 @ nrm, 0) * sees / np.pi
pe = np.concatenate([X2, W2], 1); exS = trace(sc, 'prad', pe, 'bsx', 32, **e_).reshape(-1, 5); olS = trace(sc, 'lay', pe, 'bsl', NS, **e_).reshape(-1, 19)
c1 = cread(X2, W2, 1, 'd1'); c2 = cread(X2, W2, 2, 'd2'); tr = wl @ exS[:, 0]
lost = wl * np.maximum(exS[:, 0] - c1[:, 0], 0); m = lost > 0; t = c1[:, 2].astype(int)
print(f'{sc} cell {cell} point {np.round(p, 2).tolist()}: exact {tr:.4f}, today {wl @ c1[:, 0]:.4f}, lost {lost.sum():.4f}')
# the surface where today's line ended: the eye's texel direction times the store's first distance
sp = ws[t] / np.maximum(store[t, 1], 1e-9)[:, None]; key = np.round(sp[m] / 2) * 2; ks, inv = np.unique(key, axis=0, return_inverse=True); s = np.bincount(inv.ravel(), lost[m])
print('  surfaces that end the lost lines (2 m bins): share of the lost light, the surface\'s distance from the eye, its thickness (back - front) or none, the second surface\'s distance')
for i in np.argsort(-s)[:6]:
    q = np.nonzero(m)[0][inv.ravel() == i]; tt = t[q]
    th = np.where(store[tt, 2] > 0, 1 / np.maximum(store[tt, 2], 1e-12) - 1 / store[tt, 1], np.nan)
    print(f'    near {ks[i]}: share {s[i] / lost.sum():.2f}, distance {np.median(1 / store[tt, 1]):.1f} m, thickness {np.nanmedian(th) if np.isfinite(th).any() else float("nan"):.2f} m (with a back {np.isfinite(th).mean():.2f}), '
          f'second {np.median(np.where(store[tt, 4] > 0, 1 / np.maximum(store[tt, 4], 1e-12), np.inf)):.1f} m | the true first surface along the line: {np.round(np.median(olS[q, 1]), 1)} m from the place, its light {np.median(exS[q, 0]):.1f}; today reads {np.median(c1[q, 0]):.2f}, deep {np.median(c2[q, 0]):.2f} (deep ends: {np.bincount(c2[q, 1].astype(int), minlength=4).tolist()})')
# where the surroundings add light: lines whose oracle exceeds their exact light
orc = light(olS, 0); mis = wl * np.maximum(orc - exS[:, 0], 0); mm = mis > 0
print(f'  the oracle\'s misplaced light {mis.sum() / tr:.3f} of exact; of the oracle\'s light, the surroundings {(wl @ (orc - np.where(olS[:, 0] > 0, olS[:, 2], 0))) / max(wl @ orc, 1e-12):.3f}')
xo = pe[:, :3] + pe[:, 3:] * olS[:, 1:2]; key = np.round(xo[mm] / 4) * 4; ks, inv = np.unique(key, axis=0, return_inverse=True); s = np.bincount(inv.ravel(), mis[mm])
for i in np.argsort(-s)[:4]:
    q = np.nonzero(mm)[0][inv.ravel() == i]
    print(f'    oracle above exact near {ks[i]} (4 m bins): share {s[i] / max(mis.sum(), 1e-12):.2f}, exact {np.median(exS[q, 0]):.3f}, direct {np.median(olS[q, 2]):.3f}, surroundings {np.median(orc[q] - olS[q, 2]):.3f}, albedo {np.round(np.median(olS[q, 3:6], 0), 2).tolist()}, normal {np.round(np.median(olS[q, 6:9], 0), 2).tolist()}')
