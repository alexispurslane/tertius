# parts.py: for d14 and d10, per part: the carried light X at the 4 cells (frames 29 to 37), the part's weight at the eye
# F/M (what the filter uses), and the weight for light spread evenly over the part (its solid angle times its mean cosine
# over pi, by Monte Carlo over the part's directions). Also each part's light at the eye M and its mean elevation.
import numpy as np, os
exec(open(os.environ['S'] + '/p205d/decomp2.py').read().split('# ring of level 2')[0])
rng = np.random.default_rng(1); w = rng.normal(size=(2_000_000, 3)); w /= np.linalg.norm(w, axis=1)[:, None]
dOm = 4 * np.pi / len(w)
oct_ = (w[:, 0] < 0) * 1 + (w[:, 1] < 0) * 2 + (w[:, 2] < 0) * 4   # octant of the source direction
# a source SRC[d] lies in the octant of -step; directions d = 4*q + m, octant bits q of the step (negative), so source octant bits are ~q
srcoct = np.array([((SRC[d, 0] < 0) * 1 + (SRC[d, 1] < 0) * 2 + (SRC[d, 2] < 0) * 4) for d in range(32)])
cone = np.full(len(w), -1)
for o in range(8):
    ds = np.nonzero(srcoct == o)[0]; s = oct_ == o
    cone[s] = ds[np.argmax(w[s] @ SRC[ds].T, 1)]
def axes(d):
    src = SRC[d]; a = np.cross(src, [0, 1, 0]); a /= np.linalg.norm(a); return a, np.cross(src, a)
X = {f: loadw('k3', f) for f in range(29, 38)}; PH = {29: 7, 30: 8, 31: 0, 32: 1, 33: 2, 34: 3, 35: 4, 36: 5, 37: 6}
for d in (14, 10):
    s = cone == d; a, u = axes(d); t = np.stack([w[s] @ a, w[s] @ u], 1)
    part = np.clip(((t / 0.36 + 1) * 0.5 * 3).astype(int), 0, 2); part = part[:, 0] * 3 + part[:, 1]
    print(f'd{d}: cone solid angle {s.sum() * dOm:.4f} sr')
    print(' p | X at 4 cells | share | elevation | eye M (lum) | F/M eye | F/M even | eye/even')
    for p in range(9):
        q = part == p; ws = w[s][q]
        even = (np.maximum(ws[:, 1], 0).sum() * dOm) / np.pi
        f = [f for f in PH if (PH[f] + d) % 9 == p][0]; Xp, BL, CL, FL = X[f]
        eye = float(ratio(BL, CL, FL, d, p, 9) @ LUM); M = float(CL[d, p, :3] @ LUM)
        el = np.degrees(np.arcsin(ws[:, 1].mean() / np.linalg.norm(ws.mean(0))))
        print(f' {p} | {(Xp[d] @ LUM).sum():8.3f} | {FL[d, p, 2]:.3f} | {el:5.1f} | {M:9.4f} | {eye:.4f} | {even:.4f} | {eye / even if even else 0:.2f}')
