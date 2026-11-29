"""Research tool code of #47: why the plate of bucket side `side` of cell `cell` (level `l`) sends on no link: for each
link whose path crosses its plane in its column from behind (rule (e)), the link, and the plates that stop the path from
the plate's place to the link's end (passShare), with their stopped share.
usage: unsent2.py <dump prefix> <level> <x> <y> <z> <side>"""
import sys, os
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from replay import *
v = Volume(sys.argv[1], "r1b"); l = int(sys.argv[2]); C = np.array([int(x) for x in sys.argv[3:6]]); side = int(sys.argv[6])
k = bucket(l, C, side); P = [p for p in v.plates(l, C) if p.k == k][0]
print(f"plate: point {np.round(P.p, 3)}, normal {np.round(P.n, 3)}, area {np.round(P.area, 4)}, extent {np.round(P.ext, 3)}, cover {P.cover:.3f}")
print("other plates of the cell: " + "; ".join(f"side {q.k % 6} n {np.round(q.n, 2)} p {np.round(q.p, 2)} cover {q.cover:.2f}" for q in v.plates(l, C) if q.k != k))
n = 0
for off in [np.array(o) - 1 for o in np.ndindex(3, 3, 3)]:
    if not off.any(): continue
    for qq in box(np.minimum(off, 0), np.maximum(off, 0)):
        c = C - qq  # the link's destination cell, whose box holds C at qq
        if not within(l, c): continue
        frm, at = off + REF, REF.copy(); a, b = frm - qq, at - qq
        if not (P.front(b) and not P.front(a)): continue
        sa = float(a @ P.n) - P.offset; sb = float(b @ P.n) - P.offset; tt = sa / (sa - sb); hit = a + tt * (b - a)
        inside = (hit >= 0) & (hit <= 1); inside[P.axis] = True
        if not inside.all(): continue
        place = P.p + P.n / 64 + qq; lo, hi = np.minimum(qq, 0), np.maximum(qq, 0); stops = []
        for q2 in box(lo, hi):
            for Q in v.plates(l, c + q2):
                if Q.k == k: continue
                s, _ = stopped(Q, place - q2, at - q2)
                if s > 0: stops.append(f"cell {tuple(int(x) for x in c + q2)} side {Q.k % 6} (n {np.round(Q.n, 2)}, cover {Q.cover:.2f}) stops {s:.2f}")
        n += 1
        print(f"link into {tuple(int(x) for x in c)} from offset {tuple(int(x) for x in off)}: the plate's place sees the end through: " + ("; ".join(stops) if stops else "nothing (sees it)"))
print(f"{n} crossing links")
