import sys
sys.path.insert(0, "tools")
from replay import *
d = [i for i in range(DIRS) if tuple(STEPS[i]) == (-1, 1, -1)][0]
for name in ("strips1", "strips2"):
    v = Volume(name, "r1b"); R = Rules(v, "new"); R.sweep(2); R.sweep(1)
    print(f"== {name}, direction {d} {tuple(STEPS[d])}, taps {[(round(f, 2), tuple(o)) for f, o in TAPS[d] if f]}")
    for c in [(12, 4, 6), (11, 5, 5), (10, 6, 4), (9, 7, 3), (8, 8, 2), (12, 5, 6), (11, 6, 5), (10, 7, 4), (9, 8, 3)]:
        c = np.array(c); parts = []
        for f, off in TAPS[d]:
            if f == 0: continue
            lk = R.neighbor(1, c, off); sh, passing, dark = R.link_light(lk, d)
            parts.append(f"tap {tuple(off)} f {f:.2f} pass {passing:.2f} sent {sh:.3f} up {R.outgoing_at(1, c + off, c, d):.3f} senders {[(round(s, 3), k % 6, tuple(coords(1, k // 6 - first(1)))) for s, k in lk[1]]}")
        print(f"  cell {tuple(c)} out {R.out[1][d][cell_index(1, c)]:.4f}: " + "; ".join(parts))
