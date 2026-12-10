# decomp2.py: as decomp.py, from the walk's dumps (frames 29 to 37, no snap of the 1 m grid). For each frame the part of
# each direction is matched against the window's slots at frame 37. Per direction: what it adds to the 4 cells' up lobe at
# k = 3 (sum over the parts, each once) and with whole cones (#208's head, frame 37), and the carried light X.
import numpy as np, os
src = open(os.environ['S'] + '/p205d/decomp.py').read().split('res = {}')[0]
exec(src)
WD = f'{S}/e205/wd'; FR = list(range(29, 38)); n = 18; L2 = np.arange(N2)
def loadw(t, f):
    p = f'{WD}/{t}/volume-{f:03d}.bin'
    X = half4(np.fromfile(p, '<u4', count=CC * DIR * 2, offset=65968512).reshape(-1, 2))
    X = np.stack([X[DIR * FIRST2 + d * N2 + CELLS, :3] for d in range(DIR)], 0)
    BL = np.fromfile(p, '<f4', count=DIR * MP * 12 * 4, offset=57105792).reshape(DIR, MP, 12, 4)[:, :, 2, :3]
    CL = np.fromfile(p, '<f4', count=DIR * MP * 4, offset=65959296).reshape(DIR, MP, 4)
    FL = np.fromfile(p, '<f4', count=DIR * MP * 4, offset=65963904).reshape(DIR, MP, 4)
    return X, BL, CL, FL
def farlobe(t, f, cells):
    p = f'{WD}/{t}/volume-{f:03d}.bin'
    filt = np.fromfile(p, '<f4', count=CC * 48, offset=28272448).reshape(CC, 12, 4)[FIRST2 + cells, 2, :3]
    field = half4(np.fromfile(p, '<u4', count=CC * DIR * 2, offset=23336000).reshape(-1, 2))
    near = (W[:, None, None] * np.stack([field[DIR * FIRST2 + d * N2 + cells, :3] for d in range(DIR)], 0)).sum(0) / W.sum()
    return (filt - near) @ LUM
# ring of level 2 at frame 37 (k3)
p37 = f'{WD}/k3/volume-037.bin'; P = 9
sums = np.fromfile(p37, '<f4', count=CC * 12 * 4, offset=81675392).reshape(12, CC, 4)[2, FIRST2:FIRST2 + N2, :3] @ LUM
far = farlobe('k3', 37, L2); c = np.stack([L2 % n, L2 // n % n, L2 // n // n], -1); best = None
for rx in range(n):
    for ry in range(n):
        for rz in range(n):
            r = (c + [rx, ry, rz]) % n; idx = r[:, 0] + n * (r[:, 1] + n * r[:, 2]); e = np.abs(np.maximum(sums[idx], 0) / P - far).max()
            if best is None or e < best[0]: best = (e, (rx, ry, rz))
print('ring', best[1], 'error', round(best[0], 7))
r = (c[CELLS] + best[1]) % n; idx = FIRST2 + r[:, 0] + n * (r[:, 1] + n * r[:, 2])
win = half4(np.fromfile(p37, '<u4', count=CC * 12 * MP * 2, offset=69558656).reshape(-1, 2))
slots = np.stack([win[(s * 12 + 2) * CC + idx, :3] @ LUM for s in range(P)], 0)
contrib = np.zeros((DIR, 4)); Xs = np.zeros((DIR, 4)); seen = np.zeros((DIR, P), int); used = []
for f in FR:
    X, BL, CL, FL = loadw('k3', f)
    per = lambda ph: np.stack([(P * X[d] * ratio(BL, CL, FL, d, (ph + d) % P, P)[None, :]) @ LUM for d in range(DIR)], 0)
    E = [per(ph) for ph in range(P)]
    m = np.array([[np.abs(E[ph].sum(0) - slots[s]).max() for s in range(P)] for ph in range(P)]); ph, s = np.unravel_index(m.argmin(), m.shape)
    print(f'frame {f}: phase {ph}, slot {s}, error {m[ph, s]:.1e} (slot mean {slots[s].mean():.4f})'); used.append(s)
    contrib += E[ph] / P
    for d in range(DIR):
        pp = (ph + d) % P; seen[d, pp] += 1; Xs[d] += FL[d, pp, 2] * (X[d] @ LUM)
print('every part of every direction once:', bool((seen == 1).all()), ' slots used', sorted(used))
win_mean = slots.mean(0); print('window mean (rebuilt)', np.round(contrib.sum(0), 4), ' dumped far lobe', np.round(farlobe('k3', 37, CELLS), 4))
def loadb(f):
    p = f'{WD}/base/volume-{f:03d}.bin'
    X = half4(np.fromfile(p, '<u4', count=CC * DIR * 2, offset=65738624).reshape(-1, 2))
    X = np.stack([X[DIR * FIRST2 + d * N2 + CELLS, :3] for d in range(DIR)], 0)
    BL = np.fromfile(p, '<f4', count=DIR * 12 * 4, offset=57105792).reshape(DIR, 1, 12, 4)[:, :, 2, :3]
    CL = np.fromfile(p, '<f4', count=DIR * 4, offset=65738112).reshape(DIR, 1, 4).copy(); CL[..., 3] = 1
    FL = np.ones((DIR, 1, 4))
    return X, BL, CL, FL
Xb, BLb, CLb, FLb = loadb(37)
cb = np.stack([(Xb[d] * ratio(BLb, CLb, FLb, d, -1, 1)[None, :]) @ LUM for d in range(DIR)], 0)
print('whole cones rebuilt', np.round(cb.sum(0), 4), ' dumped', np.round(farlobe('base', 37, CELLS), 4))
print('\nover traced far light: k3', np.round(contrib.sum(0) / FAR, 3), ' whole', np.round(cb.sum(0) / FAR, 3))
print('\n d   src(x,y,z)          | adds: whole   k3   | X: whole   k3 (share-weighted) | eye F/M: whole  k3 parts (lum)')
for d in np.argsort(-cb.sum(1)):
    if SRC[d, 1] <= 0 or (cb[d].sum() < 1e-4 and contrib[d].sum() < 1e-4): continue
    rp = [float(ratio(BL, CL, FL, d, p, P) @ LUM) for p in range(P)]
    print(f'{d:2d} {np.round(SRC[d], 2)} | {cb[d].sum():.4f} {contrib[d].sum():.4f} | {(Xb[d] @ LUM).sum():.3f} {Xs[d].sum():.3f} | {float(ratio(BLb, CLb, FLb, d, -1, 1) @ LUM):.4f} {np.round(rp, 4)}')
np.savez(f'{S}/p205d/decomp2.npz', contrib=contrib, cb=cb, Xs=Xs, Xb=np.stack([Xb[d] @ LUM for d in range(DIR)]))
