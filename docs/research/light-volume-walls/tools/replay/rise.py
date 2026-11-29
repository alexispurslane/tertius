"""Why the coarse receiver's red rises from strips1 to strips2 under the new rule (and falls under main's)."""
import sys
sys.path.insert(0, "tools")
from replay import *
rule, ext = sys.argv[1], sys.argv[2]
for name in ("strips1", "strips2"):
    v = Volume(name, ext); R = Rules(v, rule); R.sweep(2); R.sweep(1)
    print(f"== {name} {rule}/{ext}")
    c = np.array([9, 5, 5])
    for P in v.plates(1, c):
        print(f"  plate side {P.k % 6}: point {P.p.round(3)} area {P.area.round(3)} ext {P.ext.round(3)} cover {P.cover:.2f} red/area {v.light(P.k):.3f}")
    if rule != "main":
        for off in [np.array(o) - 1 for o in np.ndindex(3, 3, 3)]:
            if off[2] != 1: continue
            passing, senders = R.neighbor(1, c, off)
            print(f"  link from {tuple(off)}: pass {passing:.3f}, sends " + ", ".join(f"{s:.3f} x red {v.light(k):.3f} (side {k % 6})" for s, k in senders))
    corner, w = v.grid(1); rc = np.floor((np.array([0, 0, -2.96]) - corner) / w).astype(int)
    n = np.array([0, 0, 1.0]); parts = []; total = 0.0
    for d in range(DIRS):
        st = STEPS[d]; cos = float(-(st / np.linalg.norm(st)) @ n)
        if cos > 0: total += cos
    lobe = R.lobe(1, rc, 4)
    # red leaving the strips' layer: the outgoing red of the cells at z 4 (in front of the strips), summed, per direction
    lay = sum(R.out[1][d][cell_index(1, (x, y, 4))] for d in range(DIRS) for x in range(side_of(1)) for y in range(side_of(1)))
    own = sum(R.out[1][d][cell_index(1, (x, y, 5))] for d in range(DIRS) for x in range(side_of(1)) for y in range(side_of(1)))
    print(f"  receiver lobe {lobe:.4f}; red out of the strips' cells (z 5), all directions {own:.2f}; of the layer in front (z 4) {lay:.2f}")
    byd = []
    for d in range(DIRS):
        st = STEPS[d]; cos = float(-(st / np.linalg.norm(st)) @ n)
        if cos <= 0: continue
        R2 = R; P = [p for p in v.plates(1, rc) if p.k == bucket(1, rc, 4)][0]; at = P.p + P.n / 64; lt = tt = 0.0
        for f, off in TAPS[d]:
            if off[2] == 0 or f == 0: continue
            if rule == "main":
                lt += f * R.outgoing_at(1, rc + off, rc, d); tt += f; continue
            lk = R.link(1, rc, off + REF, at, np.minimum(off, 0), np.maximum(off, 0), P.k)
            sh, passing, dark = R.link_light(lk, d)
            lt += f * (passing * R.outgoing_at(1, rc + off, rc, d) + sh); tt += f * (1 - dark)
        byd.append((cos * (lt / tt if tt else 0) / total, d, tuple(st)))
    byd.sort(reverse=True)
    print("  receiver lobe by direction: " + ", ".join(f"{s} {x:.4f}" for x, d, s in byd[:6]))
