# plane179.py <diag bin> <mesh dir> sample level cellx celly cellz slot: the plane, and the true triangles in its cell
# that face along it, with their job's flags (movers) and distance from the sample's start.
import sys, numpy as np
sys.path.insert(0, sys.argv[0].rsplit('/', 1)[0])
from mesh import Scene, plane_normal
a = np.fromfile(sys.argv[1], dtype=np.float32).reshape(-1, 4); sc = Scene(sys.argv[2])
i, L, cx, cy, cz, slot = map(int, sys.argv[3:9])
HEAD, LH, CR = 4, 4, 4; LR = LH + 16 * CR + 1; SR = HEAD + 3 * LR; SIDE = [16, 16, 18]; FIRST = [0, 4096, 8192]
r = a[i * SR:(i + 1) * SR]; pos = r[0, :3].astype(float); start = r[HEAD + L * LR + 2, :3].astype(float)
g = sc.grids[L]; cell = np.array([cx, cy, cz]); gc = FIRST[L] + cx + SIDE[L] * (cy + SIDE[L] * cz)
x, y = sc.planes[gc, slot]; pn = plane_normal(np.array(int(x))); off = (int(y) & 0xffff) / 65535 * 4 - 2
center = g[:3] + (cell + 0.5) * g[3]
print(f"plane n {pn.round(3)} facing {(int(x)>>24)&7}; start's signed distance {(np.dot(pn, start-center)-off*g[3])*100:.1f} cm; place's {(np.dot(pn, pos-center)-off*g[3])*100:.1f} cm")
lo = g[:3] + cell * g[3]; hi = lo + g[3]
t, ids = sc.near((lo + hi) / 2, 0.5 * g[3])
nr = np.cross(t[:, 1] - t[:, 0], t[:, 2] - t[:, 0]); ar = np.linalg.norm(nr, axis=1) / 2; ok = ar > 1e-10
t, nr, ar, ids = t[ok], nr[ok] / (2 * ar[ok, None]), ar[ok], ids[ok]
m = nr @ pn > 0.5
jobs = {}
for k in np.nonzero(m)[0]:
    j = int(sc.owner[ids[k]]); d = np.dot(pn, t[k].mean(0) - center) - off * g[3]
    e = jobs.setdefault(j, [0, 0, 1e9, -1e9]); e[0] += ar[k]; e[1] += 1; e[2] = min(e[2], d); e[3] = max(e[3], d)
for j, (A, n, dmin, dmax) in sorted(jobs.items(), key=lambda kv: -kv[1][0]):
    jb = sc.jobs[j]
    print(f"  job {j} flags {int(jb['flags']):#x} material {int(jb['material'])} tris {n} area {A*1e4:.0f} cm2, centroid offset from plane {dmin*100:.1f} to {dmax*100:.1f} cm")
