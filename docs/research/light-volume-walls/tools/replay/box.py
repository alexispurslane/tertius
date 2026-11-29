"""The closed box's condition 1 in the replay: the largest red lobe that reads outside the box, over the largest red
outgoing light of a cell whose reference point lies inside, for each rule and extent."""
import sys, time
sys.path.insert(0, "tools")
from replay import *
name = sys.argv[1]; combos = [tuple(x.split("/")) for x in sys.argv[2].split(",")]
for rule, ext in combos:
    v = Volume(name, ext); R = Rules(v, rule); t = time.time(); res = []
    for l in range(LEVELS - 1, -1, -1):
        R.sweep(l)
    for l in (0, 1):
        corner, w = v.grid(l); s = side_of(l)
        lo = np.floor((v.lo - corner) / w).astype(int) - 2; hi = np.floor((v.hi - corner) / w).astype(int) + 2
        inside = outside = 0.0; where = None
        for i in range(s ** 3):
            c = np.array(coords(l, i))
            if (c < lo).any() or (c > hi).any(): continue
            ref = v.world(l, c, REF)
            if ((ref > v.lo) & (ref < v.hi)).all():
                inside = max(inside, R.out[l][:, i].max()); continue
            for side in range(6):
                p, _ = R.place(l, c, side)
                if ((p > v.lo) & (p < v.hi)).all(): continue
                val = R.lobe(l, c, side)
                if val > outside: outside, where = val, (tuple(c), side, p.round(3))
        res.append(f"level {l}: out {outside:.3g} / in {inside:.3g} = {outside / max(inside, 1e-30):.3g} at {where}")
    print(f"{rule}/{ext} ({time.time() - t:.0f} s): " + "; ".join(res), flush=True)
