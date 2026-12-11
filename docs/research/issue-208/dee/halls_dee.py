# halls_dee.py: design D against C in the closed halls, where every far lobe inside the hall must be 0. The halls have no scene for
# the tracer, so the border table comes from the engine's own far store of the dump (dumpc/i1.0, the engine's inset of 1 m), read by
# cread4 as today's engine reads it. C sweeps each lobe of the border table; D takes T_d (the sweep of a border of ones) times the
# border table at the cell's own exit point (dee.py). Per hall: the mean and the largest far lobe over the 1 m cells inside the hall,
# over all six lobes, and the largest sum of T_d over the cells inside, which D can spread to a closed room.
import sys, os, numpy as np
sys.argv = ['turn.py', 'hall30', '1']
src = open('turn.py').read().split('ROWS=dict(')[0].replace("X=exact(sc,D,Q)[...,0]", "X=None").replace("dumpc/i2.0", "dumpc/i1.0")
from c2 import enters, store as gstore, ROOM
PT = os.environ['S'] + '/pt8'
AXN = np.array([(1, 0, 0), (-1, 0, 0), (0, 1, 0), (0, -1, 0), (0, 0, 1), (0, 0, -1)], float); yaw = np.deg2rad(30)
def cread1(st, N, P, Wd, tag):
    st.astype(float).tofile(f'{PT}/cs4-{tag}.bin'); np.concatenate([P, Wd], 1).astype(float).tofile(f'{PT}/ci4-{tag}.bin')
    import subprocess; subprocess.run([f'{PT}/cread4', f'{PT}/cs4-{tag}.bin', str(N), f'{PT}/ci4-{tag}.bin', f'{PT}/co4-{tag}.bin', '1'], check=True)
    return np.fromfile(f'{PT}/co4-{tag}.bin').reshape(-1, 4)[:, 0]
for hall in sys.argv_halls if hasattr(sys, 'argv_halls') else ('hall17', 'hall30', 'hall40', 'hall30turned', 'hall30open'):
    g = dict(); sys.argv = ['turn.py', hall, '1']; exec(src, g)
    v, D, Q, I, lo, sweepW, Wdump, ID, CONE, SRC, W_, M, exitT = (g[k] for k in ('v', 'D', 'Q', 'I', 'lo', 'sweepW', 'Wdump', 'ID', 'CONE', 'SRC', 'W_', 'M', 'exitT'))
    L_, inv, N = gstore(f'{g["PT"]}/dumpc/i1.0/{hall}'); st = np.zeros((len(L_), 6)); st[:, 0] = L_; st[:, 1] = inv
    Pl = np.repeat(Q, M, 0); Wl = CONE[D].reshape(-1, 3); r = cread1(st, N, Pl, Wl, 'hall')
    T = sweepW(lambda d, o: np.ones(len(o)), Wdump)[2]; pts = v.points(2) + lo
    if hall == 'hall17': a, b = map(np.array, ROOM['hall17']); ins = ((pts > a + .02) & (pts < b - .02)).all(1)
    else:
        h = 15 if '30' in hall else 20; rot = yaw if 'turned' in hall else 0; Mr = np.array([[np.cos(rot), 0, -np.sin(rot)], [0, 1, 0], [np.sin(rot), 0, np.cos(rot)]]); q = pts @ Mr.T
        ins = (abs(q[:, 1]) < 1.98) & (abs(q[:, [0, 2]]) < h - .02).all(1)
    cells = np.nonzero(ins)[0]; lw = W_[D][:, None] / M
    def exitPlace(p, d, w=None):
        w = SRC[d] if w is None else w; t = exitT(p[None], w[None], lo, 18.)[0]; X = p + w * t; ta = [((lo[k] + 18 if w[k] > 0 else lo[k]) - p[k]) / w[k] for k in range(3)]; a = int(np.argmin(ta))
        u, v_ = (a + 1) % 3, (a + 2) % 3; fu, fv = X[u] - lo[u] - .5, X[v_] - lo[v_] - .5; i0, j0 = int(np.clip(np.floor(fu), -1, 17)), int(np.clip(np.floor(fv), -1, 17)); out = []
        for di, wi in ((0, 1 - (fu - i0)), (1, fu - i0)):
            for dj, wj in ((0, 1 - (fv - j0)), (1, fv - j0)):
                O = np.zeros(3, int); O[a] = 18 if w[a] > 0 else -1; O[u] = i0 + di; O[v_] = j0 + dj
                if enters(d, O[None])[0]: out.append((int(ID(O[None])[0]), max(wi, 0) * max(wj, 0)))
        s = sum(x[1] for x in out); return [(i, x / s) for i, x in out] if s > 0 else []
    EX = {(c, d): exitPlace(pts[c], d) for c in cells for d in range(32)}
    PX = [sweepW(lambda d, o, k=k: np.clip(lo[k] + o[:, k] + .5, lo[k], lo[k] + 18), Wdump)[2] for k in range(3)]
    def meanDir(c, d):
        if T[d][c] < 1e-9: return SRC[d]
        w = np.array([PX[k][d][c] for k in range(3)]) / T[d][c] - pts[c]; l = np.linalg.norm(w); return SRC[d] if l < 1e-6 else w / l
    EXX = {(c, d): exitPlace(pts[c], d, meanDir(c, d)) for c in cells for d in range(32)}
    # where D's axis exit lies: the height of the exit point, inside the hall's slab (|y| < 2) or outside it
    exY = {(c, d): (pts[c] + SRC[d] * exitT(pts[c][None], SRC[d][None], lo, 18.)[0])[1] for c in cells for d in range(32)}
    exYX = {(c, d): (pts[c] + meanDir(c, d) * exitT(pts[c][None], meanDir(c, d)[None], lo, 18.)[0])[1] for c in cells for d in range(32)}
    Cl, Dl, DXl, Din, Dout, DXout = [], [], [], 0., 0., 0.
    for n in AXN:
        b = np.zeros((32, 8000)); b[D, I] = (r.reshape(-1, M) * np.maximum(CONE[D] @ n, 0) * lw).sum(1) / np.pi
        F = sweepW(lambda d, o: b[d][ID(o)], Wdump)[2]; Cl.append(sum(F[d][cells] for d in range(32)))
        Dl.append(np.array([sum(T[d][c] * sum(x * b[d][i] for i, x in EX[c, d]) for d in range(32)) for c in cells]))
        DXl.append(np.array([sum(T[d][c] * sum(x * b[d][i] for i, x in EXX[c, d]) for d in range(32)) for c in cells]))
        for c in cells:
            for d in range(32):
                val = T[d][c] * sum(x * b[d][i] for i, x in EX[c, d]); vx = T[d][c] * sum(x * b[d][i] for i, x in EXX[c, d])
                if abs(exY[c, d]) < 2: Din += val
                else: Dout += val
                if abs(exYX[c, d]) >= 2: DXout += vx
    Cl, Dl, DXl = np.array(Cl), np.array(Dl), np.array(DXl); Ts = sum(T[d][cells] for d in range(32))
    bmax = max(1e-12, np.max([((r.reshape(-1, M) * np.maximum(CONE[D] @ n, 0) * lw).sum(1) / np.pi).max() for n in AXN]))
    print(f'{hall}: {len(cells)} cells inside. Far lobes inside (truth 0): C mean {Cl.mean():.5f} largest {Cl.max():.4f} | D mean {Dl.mean():.5f} largest {Dl.max():.4f} | '
          f'DX mean {DXl.mean():.5f} largest {DXl.max():.4f} | D from axis exits inside the slab {Din:.2f}, outside it {Dout:.2f}; DX from exits outside {DXout:.2f} | '
          f'the brightest border lobe {bmax:.3f}; sum of T_d inside: mean {Ts.mean():.4f} largest {Ts.max():.4f} (32 for a cell that sees out every way)', flush=True)
