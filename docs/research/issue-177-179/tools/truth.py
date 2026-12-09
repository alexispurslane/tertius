# truth.py <diag bin> <mesh dir> <samples> ids...: for each sample, the true surfaces along its normal within 30 cm,
# and the true surfaces in the cell of the plane that the gap search found (by facing and offset).
import sys, numpy as np
sys.path.insert(0, sys.argv[0].rsplit('/', 1)[0])
from mesh import Scene, segment_hits, plane_normal
a = np.fromfile(sys.argv[1], dtype=np.float32).reshape(-1, 4); sc = Scene(sys.argv[2])
N = int(sys.argv[3]); HEAD, LH, CR = 4, 4, 4; LR = LH + 16 * CR + 1; SR = HEAD + 3 * LR
SIDE = [16, 16, 18]; FIRST = [0, 4096, 8192]
for i in map(int, sys.argv[4:]):
    r = a[i * SR:(i + 1) * SR]; pos = r[0, :3].astype(float); n = r[1, :3].astype(float); n /= np.linalg.norm(n)
    print(f"sample {i} pos {pos.round(3)} n {n.round(3)}")
    t, ids = sc.near(pos, 0.6)
    h = segment_hits(t, pos - 0.02 * n, pos + 0.30 * n)
    for k in np.argsort(h):
        if np.isnan(h[k]): break
        tri = t[k]; tn = np.cross(tri[1] - tri[0], tri[2] - tri[0]); tn /= np.linalg.norm(tn)
        print(f"   true hit at {(h[k]*0.32-0.02)*100:6.2f} cm along n, tri normal {tn.round(2)} dot n {np.dot(tn, n):+.2f} job {sc.owner[ids[k]]}")
    for L in (1, 2):
        b = r[HEAD + L * LR:]
        for c in range(8):
            cr = b[LH + c * CR: LH + (c + 1) * CR]
            if cr[0, 3] > 0.5:
                ls = int(cr[1, 3]); cell = cr[2, :3].astype(int); lvl = ls // 100; slot = ls % 100
                g = sc.grids[lvl]; gc = FIRST[lvl] + cell[0] + SIDE[lvl] * (cell[1] + SIDE[lvl] * cell[2])
                x, y = sc.planes[gc, slot]; pn = plane_normal(np.array(int(x))); off = (int(y) & 0xffff) / 65535 * 4 - 2
                center = g[:3] + (cell + 0.5) * g[3]
                print(f"   L{L} own corner {c} blocked by L{lvl} slot {slot} cell {cell}: plane n {pn.round(3)} offset {off*g[3]*100:.1f} cm; place's offset {np.dot(pn, pos-center)*100:.1f} cm")
                # true triangles in that cell box (+1/8 margin), grouped by normal near pn or -pn and offset
                lo = g[:3] + cell * g[3] - 0.125 * g[3]; hi = lo + 1.25 * g[3]
                tt, _ = sc.near((lo + hi) / 2, 0.625 * g[3])
                nr = np.cross(tt[:, 1] - tt[:, 0], tt[:, 2] - tt[:, 0]); ar = np.linalg.norm(nr, axis=1) / 2; ok = ar > 1e-9
                tt, nr, ar = tt[ok], nr[ok] / (2 * ar[ok, None]), ar[ok]
                dots = nr @ pn; offs = (tt.mean(1) - center) @ pn
                for sgn in (1, -1):
                    m = dots * sgn > 0.9
                    if m.any():
                        hist = {}
                        for o, A in zip(offs[m], ar[m]): hist[round(o * 100)] = hist.get(round(o * 100), 0) + A
                        print(f"      true tris with normal {'+' if sgn>0 else '-'}pn: offset cm -> area cm2: " + ", ".join(f"{k}:{v*1e4:.0f}" for k, v in sorted(hist.items())))
                break
