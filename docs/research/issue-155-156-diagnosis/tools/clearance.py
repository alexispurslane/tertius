# clearance.py <diag run> <mesh run> scene:first-last...: for each false-blocked own line, the line's least distance to the true mesh.
import sys, json, numpy as np
sys.path.insert(0, sys.argv[0].rsplit("/", 1)[0])
from mesh import Scene, point_tri_dist
D, M = sys.argv[1], sys.argv[2]
rows = json.load(open(D + "/rows.json")); REC = 9
for spec in sys.argv[3:]:
    scene, rng = spec.split(":"); a0, a1 = map(int, rng.split("-"))
    sc = Scene(f"{M}/{scene}-mesh"); a = np.fromfile(f"{D}/{scene}.bin", dtype=np.float32).reshape(-1, 4)
    for r in rows:
        if r["scene"] != scene or not (a0 <= r["i"] <= a1) or r.get("open") or r["crossesAt"] is not None or r["kind"] != "own":
            continue
        base = (((r["i"] * 3 + r["level"]) * 8 + r["c"]) * 2) * REC
        rec = a[base: base + REC]
        s = rec[6][:3].astype(np.float64); e = rec[7][:3].astype(np.float64)
        t, _ = sc.near((s + e) / 2, np.linalg.norm(e - s) / 2 + 0.3)
        ds = [point_tri_dist(s + (e - s) * u, t).min() for u in np.linspace(0, 1, 120)]
        k = int(np.argmin(ds)); h = 0.25 * 2 ** r["grid"]
        print(f"{scene} #{r['i']} L{r['level']} c{r['c']} w {r['w']:.3f}: line clears the mesh by {min(ds)*100:.1f} cm (= {min(ds)/h:.3f} of the blocking grid's cell) at {k/119:.2f} of its length; hit {r['dmesh']*100:.1f} cm off")
