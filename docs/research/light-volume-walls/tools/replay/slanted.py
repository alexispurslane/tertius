import sys, math, time
sys.path.insert(0, "tools")
from replay import *
a = math.pi / 6; normal = np.array([-math.cos(a), math.sin(a), 0]); middle = np.array([1.7, 0, -4.32]) * 0.25
for rule, ext in [tuple(x.split("/")) for x in sys.argv[1].split(",")]:
    v = Volume("wash-slanted", ext); R = Rules(v, rule); t = time.time()
    for l in (2, 1, 0): R.sweep(l)
    corner, w = v.grid(0); cells = []
    for x in np.arange(-4, 4, 0.05):
        for y in np.arange(-1.45, 1.5, 0.1):
            p = np.array([x * 0.25, y * 0.25, -4.32 * 0.25 + 0.001]); d = (p - middle) @ normal
            if 0.1 * 0.25 < d < 1.1 * 0.25: cells.append(tuple(np.floor((p - corner) / w).astype(int)))
    lob = {c: R.lobe(0, np.array(c), 4) for c in set(cells)}
    gpu = np.mean([v.F[v.FILT + 4 * ((first(0) + cell_index(0, c)) * 12 + 4)] for c in cells])
    print(f"slanted {rule}/{ext}: mean red lobe {np.mean([lob[c] for c in cells]):.4g} (gpu {gpu:.4g}) {time.time() - t:.0f} s", flush=True)
