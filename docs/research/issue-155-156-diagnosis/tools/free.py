# free.py <diag run> <mesh run>: for each sample, the free distance along the normal and the start's distance to the mesh.
import sys, numpy as np
sys.path.insert(0, sys.argv[0].rsplit("/", 1)[0])
from mesh import Scene, segment_hits, point_tri_dist
D, M = sys.argv[1], sys.argv[2]
NS = 16; REC = 9; HEAD = 6; CR = NS * 3 * 8 * 2 * REC
for scene, rng in (("seat", range(0, 6)), ("cabin", range(6, 12)), ("cockpit", range(12, 16))):
    a = np.fromfile(f"{D}/{scene}.bin", dtype=np.float32).reshape(-1, 4)
    sc = Scene(f"{M}/{scene}-mesh")
    for i in rng:
        h = a[CR + i * HEAD: CR + i * HEAD + HEAD]
        p = h[0][:3].astype(np.float64); n = h[1][:3].astype(np.float64)
        t, _ = sc.near(p, 1.0)
        tt = segment_hits(t, p + 0.002 * n, p + 1.0 * n)
        free = np.nanmin(tt) * 1.0 if np.any(~np.isnan(tt)) else None
        st = []
        for so in (0.25 * 0.25, 0.125 * 0.25, 0.25 * 1.0):
            st.append(point_tri_dist(p + (so + 0.001) * n, t).min())
        print(f"{scene} #{i} free along n {free if free is None else round(free*100,1)} cm; start-to-mesh at stand-off 6.35 cm: {st[0]*100:.1f} cm, at 3.2 cm: {st[1]*100:.1f} cm, at 25 cm: {st[2]*100:.1f} cm")
