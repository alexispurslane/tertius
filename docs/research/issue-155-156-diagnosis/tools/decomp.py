# decomp.py <diag run> <mesh run> scene:first-last: each false hit's offset from the true mesh, along the plane's normal and across it.
import sys, json, numpy as np
sys.path.insert(0, sys.argv[0].rsplit("/", 1)[0])
from mesh import Scene, nearest, segment_hits
D, M = sys.argv[1], sys.argv[2]
rows = json.load(open(D + "/rows.json"))
NS = 16; REC = 9
for spec in sys.argv[3:]:
    scene, rng = spec.split(":"); a0, a1 = map(int, rng.split("-"))
    sc = Scene(f"{M}/{scene}-mesh"); a = np.fromfile(f"{D}/{scene}.bin", dtype=np.float32).reshape(-1, 4)
    for r in rows:
        if r["scene"] != scene or not (a0 <= r["i"] <= a1) or r.get("open") or r["crossesAt"] is not None or r["kind"] != "own":
            continue
        base = (((r["i"] * 3 + r["level"]) * 8 + r["c"]) * 2 + 0) * REC
        rec = a[base: base + REC]
        hit = rec[1][:3].astype(np.float64); pn = rec[2][:3].astype(np.float64)
        t, _ = sc.near(hit, 0.6)
        q, k = nearest(hit, t)
        d = hit - q
        along = float(np.dot(d, pn)); across = float(np.linalg.norm(d - along * pn))
        tn = np.cross(t[k][1] - t[k][0], t[k][2] - t[k][0]); tn /= np.linalg.norm(tn)
        # does the plane, at the hit, lie over a true surface of its own orientation? cast a short probe along the plane normal.
        probe = segment_hits(t, hit - pn * 0.15 * r.get("cellw", 1), hit + pn * 0.15 * r.get("cellw", 1))
        print(f"{scene} #{r['i']} L{r['level']} c{r['c']} w {r['w']:.3f} hit grid {r['grid']}: {np.linalg.norm(d)*100:.1f} cm from mesh = {along*100:+.1f} along plane n, {across*100:.1f} across; nearest tri n {tn.round(2)} cos to plane {float(abs(np.dot(tn, pn))):.2f}")
