# cellinfo.py <diag run> <mesh dir> <sample> : for each distinct blocking cell of the sample's level-2 own lines, its planes and true surfaces.
import json, sys, numpy as np
sys.path.insert(0, sys.argv[0].rsplit("/", 1)[0])
from mesh import Scene
rows = json.load(open(sys.argv[1] + "/rows.json")); sc = Scene(sys.argv[2]); i = int(sys.argv[3])
seen = set()
for r in rows:
    if r["i"] != i or r.get("open") or r["gc"] in seen: continue
    seen.add(r["gc"])
    g = sc.grids[r["grid"]]; c = np.array(r["cell"]); lo = g[:3] + c * g[3]
    print(f"cell L{r['grid']} {r['cell']} low {lo.round(3)} w {g[3]}")
    for k, pl in enumerate(r["planeList"]):
        print(f"   plane {k} facing {pl['facing']} n {pl['n']} offset {pl['offset']:+.3f} cells")
    for s in r["surfList"]:
        print(f"   surface facing {s['facing']} offset {s['offset']:+.3f} cells area {s['area']:.3f} face-areas tris {s['tris']}")
