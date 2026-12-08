# band.py <diag run> <mesh run>: where each false hit lies in its plane's cell: inside the box, or in the seam band.
import sys, json, numpy as np
sys.path.insert(0, sys.argv[0].rsplit("/", 1)[0])
from mesh import Scene
D, M = sys.argv[1], sys.argv[2]
NS = 16; REC = 9; CR = NS * 3 * 8 * 2 * REC
rows = json.load(open(f"{D}/rows.json"))
cache = {}
arr = {}
for r in rows:
    if r["open"] or r["crossesAt"] is not None:
        continue
    sc = r["scene"]
    a = arr.setdefault(sc, np.fromfile(f"{D}/{sc}.bin", dtype=np.float32).reshape(-1, 4))
    s = cache.setdefault(sc, Scene(f"{M}/{sc}-mesh"))
    kind = 0 if r["kind"] == "own" else 1
    base = (((r["i"] * 3 + r["level"]) * 8 + r["c"]) * 2 + kind) * REC
    hit = a[base + 1][:3].astype(np.float64)
    g = s.grids[r["grid"]]; h = g[3]
    x = (hit - g[:3]) / h - np.array(r["cell"])
    out = max(0.0, -x.min(), x.max() - 1.0)
    print(f'{sc:7s} #{r["i"]:2d} L{r["level"]} {r["kind"][:3]} c{r["c"]} w {r["w"]:.2f} grid {r["grid"]} x {x.round(3)} outside box by {out:.3f} cell ({out*h*100:.1f} cm) {"SET" if r["bit"] else "cover"} {r["cover"]:.2f} dmesh {r["dmesh"]*100:.1f} cm')
