"""Research tool code of #47, beside regions3.py: the plates and links that part main and qe at the three cockpit
regions. For each named plate: its place, normal, rectangle, cover and light, and the GPU's plate facts (whether its own
place sees its cell's reference point, whether a stored link sends it). For each named link (level, cell, offset), under
qe: its pass share, its shown plates, and every plate in its box with what it stops, whether the path crosses its plane
from behind, and whether that crossing lies in its column.
usage: regions3_probe.py <dump prefix>"""
import sys, os
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from replay import *
EYE = np.array([1.60, 1.15, -9.0])
V = Volume(sys.argv[1], "r1b"); Q = Rules(V, "qe")
facts = V.W[int(open(sys.argv[1] + "-meta.txt").read().split()[13]) // 4:][:CELLS] if "CELLS" in dir() else None
def world(l, c, local): return EYE + V.world(l, np.array(c), local)
def fact(l, c, side):
    i = first(l) + cell_index(l, c); f = int(V.W[int(open(sys.argv[1] + "-meta.txt").read().split()[13]) // 4 + i])
    return bool(f >> side & 1), bool(f >> (6 + side) & 1)
PLATES = [(1, (6, 9, 6), 5), (1, (6, 9, 6), 0), (1, (6, 9, 6), 1), (2, (7, 10, 7), 5), (2, (5, 5, 3), 2), (2, (8, 6, 3), 0)]
for l, c, side in PLATES:
    P = [p for p in V.plates(l, np.array(c)) if p.k == bucket(l, np.array(c), side)][0]
    sees, sends = fact(l, c, side)
    print(f"plate level {l} cell {c} side {side}: place {np.round(world(l, c, P.p), 3)} (in cell {np.round(P.p, 2)}), normal {np.round(P.n, 2)}, "
          f"cover {P.cover:.2f}, light {V.light(P.k):.3f}; GPU facts: sees its reference {sees}, sent by a stored link {sends}")
LINKS = [(1, (7, 8, 5), (-1, 1, 1)), (1, (7, 9, 6), (-1, 0, 0)), (1, (7, 5, 2), (-1, -1, -1)), (2, (7, 7, 5), (-1, -1, -1)),
         (2, (8, 8, 7), (0, -1, -1)), (2, (8, 9, 8), (-1, 1, -1))]
for l, c, off in LINKS:
    c = np.array(c); off = np.array(off); frm, at = off + REF, REF
    lk = Q.neighbor(l, c, off)
    print(f"link level {l} into cell {tuple(c)} from offset {tuple(off)} (from {np.round(world(l, c, frm), 2)} to {np.round(world(l, c, at), 2)}): "
          f"passes {lk[0]:.2f}, shows {[(round(s, 3), k % 6, coords(l, k // 6 - first(l))) for s, k in lk[1]]}")
    for q in box(np.minimum(off, 0), np.maximum(off, 0)):
        for P in V.plates(l, c + q):
            a, b = frm - q, at - q; s, t = stopped(P, a, b)
            crosses = (not P.front(a)) and P.front(b)
            hit = a + t * (b - a); col = hit.copy(); col[int(np.argmax(abs(P.n)))] = 0.5
            incol = bool(np.all(col >= 0) and np.all(col <= 1))
            print(f"   cell {tuple(int(x) for x in c + q)} side {P.k % 6} n {np.round(P.n, 2)} place {np.round(world(l, c + q, P.p), 2)} light {V.light(P.k):.3f}: "
                  f"stops {s:.2f}; crosses from behind {crosses}{', in its column' if crosses and incol else ''}")
