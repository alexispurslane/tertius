# Research of #261: which glass instances cover which pixels of a dumped frame, and each one's plane and material.
# usage: panes.py <frame folder> [instance]  -> prints panes, or with an instance writes <frame>/pane-<i>.npz
import sys, json, numpy as np
f = sys.argv[1]
info = json.load(open(f"{f}/dump.json"))
C = np.fromfile(f"{f}/camera.f32", np.float32).reshape(9, 4)
right, up, fwd = C[0, :3].astype(np.float64), C[1, :3].astype(np.float64), C[2, :3].astype(np.float64)
w, h = int(round(1 / C[3, 2])), int(round(1 / C[3, 3]))
T = np.fromfile(f"{f}/triangles.f32", np.float32).reshape(-1, 27)
I = np.fromfile(f"{f}/instances.f32", np.float32).reshape(-1, 16)
M = np.fromfile(f"{f}/materials.f32", np.float32).reshape(-1, 16)
dist = np.fromfile(f"{f}/distance.f32", np.float32).reshape(h, w)
glass = np.where(I[:, 7] == 1)[0]
tri = T[np.isin(T[:, 24].astype(int), glass)]
xs, ys = np.meshgrid((np.arange(w) + .5) / w * 2 - 1, (np.arange(h) + .5) / h * 2 - 1)
D = fwd[None, None] + right[None, None] * xs[..., None] - up[None, None] * ys[..., None]
D /= np.linalg.norm(D, axis=-1, keepdims=True)
best = np.full((h, w), np.inf); owner = np.full((h, w), -1); nrm = np.zeros((h, w, 3))
for t in tri:
    a, b, c = t[0:3].astype(np.float64), t[3:6].astype(np.float64), t[6:9].astype(np.float64)
    e1, e2 = b - a, c - a
    p = np.cross(D, e2); det = p @ e1
    ok = np.abs(det) > 1e-12
    inv = np.where(ok, 1 / np.where(ok, det, 1), 0)
    s = -a
    u = (p @ s) * inv
    q = np.cross(s, e1)
    v = (D @ q) * inv
    tt = (q @ e2) * inv
    hit = ok & (u >= 0) & (v >= 0) & (u + v <= 1) & (tt > 0) & (tt < best)
    best[hit] = tt[hit]; owner[hit] = int(t[24])
    n = np.cross(e1, e2); n /= np.linalg.norm(n)
    nrm[hit] = n
# Glass behind an opaque surface is not drawn.
visible = (owner >= 0) & ((dist <= 0) | (best < dist))
if len(sys.argv) == 2:
    print(f"render {w}x{h}")
    for g in glass:
        m = visible & (owner == g)
        if m.sum() == 0: continue
        yy, xx = np.nonzero(m)
        mat = M[int(I[g, 5])]
        print(f"instance {g}: {m.sum()} px, box x {xx.min()}-{xx.max()} y {yy.min()}-{yy.max()}, place {I[g,:3].round(2)}, "
              f"base {mat[0:4].round(3)}, roughness {mat[8]:.3f}, reflectance {mat[9]:.3f}")
else:
    g = int(sys.argv[2])
    m = visible & (owner == g)
    yy, xx = np.nonzero(m)
    k = len(yy) // 2
    P = D[yy[k], xx[k]] * best[yy[k], xx[k]]
    N = nrm[yy[k], xx[k]]
    if N @ D[yy[k], xx[k]] > 0: N = -N
    mat = M[int(I[g, 5])]
    cos = -(D * N).sum(-1)
    np.savez(f"{f}/pane-{g}.npz", mask=m, cos=cos, P=P, N=N, base=mat[0:4], rough=mat[8], refl=mat[9],
             box=np.array([xx.min(), yy.min(), xx.max() + 1, yy.max() + 1]))
    print(f"plane {P[0]:.5f},{P[1]:.5f},{P[2]:.5f},{N[0]:.5f},{N[1]:.5f},{N[2]:.5f} f0 {0.16 * mat[9] ** 2:.5f} rough {mat[8]:.4f} "
          f"window {xx.min()},{yy.min()},{xx.max() + 1},{yy.max() + 1} px {m.sum()}")
