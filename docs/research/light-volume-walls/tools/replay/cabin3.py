"""Research tool code of #47: from which directions the nose's back-side glow (A - B) reaches the lobes that the cabin
floor's broad specular read takes, in the 1 m grid. The replay's sweep under (e) gives each cell's incoming light per
direction; for the lobes (cell faces without surface) that the floor pixels' reads weigh, A - B is split by the travel
direction: upward (from below the floor's plane), level, or downward. usage: cabin3.py A/f60 B/f60"""
import sys, os, math
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import replay
from replay import *
exec(open(os.path.join(os.path.dirname(os.path.abspath(__file__)), "cabin2.py")).read().split("for name, (x0, y0, w0, h0)")[0].replace("SPEC = \"--specular\" in sys.argv", "SPEC = True"))
x0, y0, w0, h0 = REGIONS["cabin floor"]; s = W / 1280
l = 2; corner, w = A.grid(l)
weights = {}
for y in range(int(y0 * s), int((y0 + h0) * s), 3):
    for x in range(int(x0 * s), int((x0 + w0) * s), 3):
        if dist[y, x] <= 0: continue
        d = np.array([((x + 0.5) / W * 2 - 1) * tanX, (1 - (y + 0.5) / H * 2) * tanY, -1.0]); d /= np.linalg.norm(d)
        g = octa(nrm[y, x, 2:4]); wd = R @ d; r = wd - 2 * (wd @ g) * g; p = wd * dist[y, x]
        q = (p - corner) / w + 0.45 * g; local = q - 0.5; b0 = np.floor(local).astype(int); f = local - b0
        for dd in np.ndindex(2, 2, 2):
            wt = np.prod([f[k] if dd[k] else 1 - f[k] for k in range(3)]); cc = tuple(b0 + np.array(dd))
            for a in range(3):
                side = 2 * a + (1 if r[a] < 0 else 0)
                if A.area_normal(bucket(l, np.array(cc), side))[3] > 0: continue
                weights[(cc, side)] = weights.get((cc, side), 0) + wt * r[a] ** 2
print(f"{len(weights)} lobes weighed; by side: " + ", ".join(f"side {sd}: {sum(v for (c, s2), v in weights.items() if s2 == sd):.1f}" for sd in range(6)))
res = {}
for name, v in (("A", A), ("B", B)):
    Rr = Rules(v, "col"); Rr.sweep(2); res[name] = Rr
    print(f"swept {name}", flush=True)
up = level = down = 0.0; byside = {}
for (cc, side), wt in weights.items():
    i = cell_index(l, cc); nvec = np.zeros(3); nvec[side // 2] = 1 if side % 2 == 0 else -1; tot = 0.0; parts = []
    for d in range(DIRS):
        st = STEPS[d] / np.linalg.norm(STEPS[d]); cos = float(-st @ nvec)
        if cos <= 0: continue
        tot += cos; parts.append((cos, st, res["A"].inc[l][d][i] - res["B"].inc[l][d][i]))
    for cos, st, diff in parts:
        x = wt * cos * diff / tot
        if st[1] > 0.05: up += x
        elif st[1] < -0.05: down += x
        else: level += x
        byside[side] = byside.get(side, 0) + x
total = up + level + down
print(f"weighted A - B (red) of those lobes: {total:.4f}: traveling upward (from below the floor's plane) {up:.4f} ({up / total:.0%}), level {level:.4f}, downward {down:.4f}; by side " + ", ".join(f"{k}: {v:.4f}" for k, v in sorted(byside.items())))
