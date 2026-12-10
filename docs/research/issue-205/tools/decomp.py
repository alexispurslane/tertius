# decomp.py: the walk's 4 floor cells (1 m grid, w30), the far part of the up lobe rebuilt from the dumps as the filter
# builds it, direction by direction, at k = 1 and k = 3 (and 2). For each frame f and direction d the filter adds
# P * X(d, f) * F[d][p] / M[d][p] (or the uniform share where the part is dark at the eye), with p = (phase + d) mod P, and
# the window shows the mean over P frames. X = farField at the cell. The phase is found by matching the dumped lobes.
import numpy as np, os
S = os.environ['S']; D = f'{S}/p205d/dump'; CC = 14024; DIR = 32; MP = 9; FIRST2 = 8192; N2 = 18 ** 3; LUM = np.array([.2126, .7152, .0722])
CELLS = np.array([2078, 1754, 1430, 1106]); FAR = np.array([.212, .359, .346, .453]); FR = list(range(23, 32))
def steps():
    o = []
    for d in range(32):
        v = np.ones(3); m = d % 4
        if m < 3: v[m] = 3
        q = d // 4; o.append(v * (1 - 2 * np.array([q & 1, q >> 1 & 1, q >> 2])))
    return np.array(o)
SRC = -steps() / np.linalg.norm(steps(), axis=1)[:, None]; DIAG = 0.3271
W = np.where(np.arange(32) % 4 == 3, DIAG, (np.pi / 2 - DIAG) / 3) * np.maximum(SRC[:, 1], 0)
def uni(d):  # farUniformShare(d, axis 1).x
    m = d % 4; return 0.0582855 if m == 3 else 0.1144036 if m == 1 else 0.0386556
def half4(u): return np.frombuffer(u.astype('<u4').tobytes(), '<f2').astype(np.float64).reshape(u.shape[:-1] + (4,))
def load(k, f):
    p = f'{D}/k{k}/volume-{f:03d}.bin'
    X = half4(np.fromfile(p, '<u4', count=CC * DIR * 2, offset=65968512).reshape(-1, 2))
    X = np.stack([X[DIR * FIRST2 + d * N2 + CELLS, :3] for d in range(DIR)], 0)  # [d, cell, 3]
    filt = np.fromfile(p, '<f4', count=CC * 48, offset=28272448).reshape(CC, 12, 4)[FIRST2 + CELLS, 2, :3]
    field = half4(np.fromfile(p, '<u4', count=CC * DIR * 2, offset=23336000).reshape(-1, 2))
    near = (W[:, None, None] * np.stack([field[DIR * FIRST2 + d * N2 + CELLS, :3] for d in range(DIR)], 0)).sum(0) / W.sum()
    BL = np.fromfile(p, '<f4', count=DIR * MP * 12 * 4, offset=57105792).reshape(DIR, MP, 12, 4)[:, :, 2, :3]
    CL = np.fromfile(p, '<f4', count=DIR * MP * 4, offset=65959296).reshape(DIR, MP, 4)
    FL = np.fromfile(p, '<f4', count=DIR * MP * 4, offset=65963904).reshape(DIR, MP, 4)
    return X, filt - near, BL, CL, FL
def ratio(BL, CL, FL, d, p, P):  # F/M for part p of d (p < 0: whole cone)
    if p < 0:
        F = BL[d, :P].sum(0); w = CL[d, :P, 3]; M = (w[:, None] * CL[d, :P, :3]).sum(0) / max(w.sum(), 1e-30); s = 1.0
    else:
        F = BL[d, p]; M = CL[d, p, :3]; s = FL[d, p, 2]
    return np.where(M > 0, F / np.where(M > 0, M, 1), uni(d) * s)
res = {}
for k in (1, 2, 3):
    P = k * k; data = [load(k, f) for f in FR]; BL, CL, FL = data[0][2:]
    if P == 1:
        per = np.stack([data[-1][0][d] * ratio(BL, CL, FL, d, -1, 1)[None, :] for d in range(DIR)], 0)  # [d, cell, 3]
        est = per.sum(0); best = 0; err = np.abs(est @ LUM - data[-1][1] @ LUM).max()
        Xd = data[-1][0]
    else:
        best, err = None, 9e9
        for f0 in range(P):
            per = np.zeros((DIR, 4, 3)); Xs = np.zeros((DIR, 4, 3))
            for i, f in enumerate(FR):
                for d in range(DIR):
                    p = (f0 + i + d) % P
                    per[d] += P * data[i][0][d] * ratio(BL, CL, FL, d, p, P)[None, :] / P
                    Xs[d] += data[i][0][d] * FL[d, p, 2]
            e = np.abs(per.sum(0) @ LUM - data[-1][1] @ LUM).max()
            if e < err: best, err, bper, bX = f0, e, per, Xs
        per, Xd = bper, bX
    res[k] = (per @ LUM, Xd @ LUM, BL, CL, FL)
    dumped = data[-1][1] @ LUM
    print(f'k={k}: phase offset {best}, largest error of the rebuilt far lobe {err:.2e} against the dumped one (mean {dumped.mean():.4f}); '
          f'rebuilt over traced {np.round(per.sum(0) @ LUM / FAR, 3)}')
print('\nPer direction, summed over the 4 cells. contrib = what the direction adds to the up lobe; X = carried far light (k > 1: share-weighted mean of the parts).')
print(' d  src.y | contrib k1   k2   k3 |  X k1     k2     k3  | eye F/M k1 (whole)')
tot = {k: res[k][0].sum(1) for k in res}
order = np.argsort(-tot[1])
for d in order:
    if SRC[d, 1] <= 0: continue
    r1 = ratio(res[1][2], res[1][3], res[1][4], d, -1, 1) @ LUM
    print(f'{d:2d} {SRC[d,1]:5.2f} | {tot[1][d]:.4f} {tot[2][d]:.4f} {tot[3][d]:.4f} | {res[1][1][d].sum():.4f} {res[2][1][d].sum():.4f} {res[3][1][d].sum():.4f} | {r1:.4f}')
print('sum', {k: round(float(tot[k].sum()), 4) for k in tot})
