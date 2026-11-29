import sys, math
sys.path.insert(0, "tools")
from replay import *
a = math.pi / 6; normal = np.array([-math.cos(a), math.sin(a), 0]); middle = np.array([1.7, 0, -4.32]) * 0.25
def blend(R, v, world, l=0):
    corner, w = v.grid(l); q = (world - corner) / w + np.array([0, 0, 0.45]); local = q - 0.5
    base = np.floor(local).astype(int); f = local - base; total = 0.0
    for cz in (0, 1):
        for cy in (0, 1):
            for cx in (0, 1):
                wt = (f[0] if cx else 1 - f[0]) * (f[1] if cy else 1 - f[1]) * (f[2] if cz else 1 - f[2])
                if wt > 0:
                    key = tuple(base + np.array([cx, cy, cz]))
                    if key not in CACHE: CACHE[key] = R.lobe(l, np.array(key), 4)
                    total += wt * CACHE[key]
    return total
res = {}
for rule, ext in [tuple(x.split("/")) for x in sys.argv[1].split(",")]:
    v = Volume("wash-slanted", ext); R = Rules(v, rule); CACHE = {}
    for l in (2, 1, 0): R.sweep(l)
    pts = []
    for x in np.arange(-4, 4, 0.1):
        for y in np.arange(-1.45, 1.5, 0.1):
            p = np.array([x * 0.25, y * 0.25, -4.32 * 0.25]); d = (p - middle) @ normal
            if 0.1 * 0.25 < d < 1.1 * 0.25: pts.append(p)
    res[rule] = np.mean([blend(R, v, p) for p in pts])
    print(f"slanted {rule}/{ext}: mean pixel blend {res[rule]:.4g}", flush=True)
if "new" in res:
    for r in res: print(f"  {r}: estimated measured/arithmetic {0.6409 * res[r] / res['new']:.3f} (scaled from (c)'s GPU 0.6409)")
