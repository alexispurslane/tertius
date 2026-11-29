"""Research tool code of #47: where the nose's back-side glow (A - B) that reaches the cabin's left wall comes from. In the
1 m grid, under rule (e): the left wall's plate with the largest A - B of its own lobe; its direction and tap that bring
the most of it; then upstream, cell by cell along that direction, the tap or the shown light of the link that brings
the most of A - B, until a plate's own light (shown) holds it or the path leaves the grid.
usage: trace.py A/f60 B/f60"""
import sys, os
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from replay import *
EYE = np.array([1.60, 1.15, -9.0])
VA, VB = Volume(sys.argv[1], "r1b"), Volume(sys.argv[2], "r1b")
RA, RB = Rules(VA, "col"), Rules(VB, "col")
l = 2
for R in (RA, RB): R.sweep(l)
corner, w = VA.grid(l)
def world(c, local=REF): return EYE + corner + (np.array(c) + local) * w
best = None
for i in range(side_of(l) ** 3):
    c = np.array(coords(l, i))
    for P in VA.plates(l, c):
        p = VA.world(l, c, P.p) + EYE
        if not (P.n[0] > 0.7 and p[0] < -1.2 and -1.0 < p[1] < 1.6 and -12.5 < p[2] < -8.0): continue
        d = RA.lobe(l, c, P.k % 6) - RB.lobe(l, c, P.k % 6)
        if best is None or d > best[0]: best = (d, tuple(int(x) for x in c), P)
d0, C, P = best
print(f"left wall plate: cell {C} side {P.k % 6}, world {np.round(VA.world(l, np.array(C), P.p) + EYE, 2)}, normal {np.round(P.n, 2)}, lobe A-B {d0:.4f} (A {RA.lobe(l, C, P.k % 6):.4f})")
n = np.zeros(3); s = P.k % 6; n[s // 2] = 1 if s % 2 == 0 else -1
at = P.p + P.n / 64; terms = []
for dd in range(DIRS):
    st = STEPS[dd]; cos = float(-(st / np.linalg.norm(st)) @ n)
    if cos <= 0: continue
    for f, off in TAPS[dd]:
        if off[s // 2] == 0 or f == 0: continue
        lA = RA.link(l, np.array(C), off + REF, at, np.minimum(off, 0), np.maximum(off, 0), P.k)
        shA, pA, _ = RA.link_light(lA, dd); lB = RB.link(l, np.array(C), off + REF, at, np.minimum(off, 0), np.maximum(off, 0), P.k)
        shB, pB, _ = RB.link_light(lB, dd)
        u = np.array(C) + off
        oA = RA.outgoing_at(l, u, np.array(C), dd); oB = RB.outgoing_at(l, u, np.array(C), dd)
        terms.append((cos * f * (pA * oA + shA - pB * oB - shB), dd, tuple(int(x) for x in off), pA, shA - shB))
terms.sort(key=lambda t: -t[0])
print("largest terms of the plate's lobe (cos x tap weight x A-B): " + "; ".join(f"dir {t[1]} {tuple(STEPS[t[1]])} tap {t[2]}: {t[0]:.4f} (pass {t[3]:.2f}, shown A-B {t[4]:.4f})" for t in terms[:4]))
_, dd, off, _, _ = terms[0]; cell = np.array(C) + np.array(off); step = 0
while within(l, cell) and step < 30:
    step += 1; i = cell_index(l, cell); parts = []
    for f, o in TAPS[dd]:
        if f == 0: continue
        lA = RA.neighbor(l, cell, o); shA, pA, _ = RA.link_light(lA, dd); lB = RB.neighbor(l, cell, o); shB, pB, _ = RB.link_light(lB, dd)
        u = cell + o; oA = RA.outgoing_at(l, u, cell, dd); oB = RB.outgoing_at(l, u, cell, dd)
        parts.append((f * (pA * oA - pB * oB), f * (shA - shB), tuple(int(x) for x in o), pA, lA))
    total = RA.out[l][dd][i] - RB.out[l][dd][i]
    plates = "; ".join(f"side {q.k % 6} n {np.round(q.n, 2)} cover {q.cover:.2f}" for q in VA.plates(l, cell))
    print(f"step {step}: cell {tuple(int(x) for x in cell)} at {np.round(world(cell), 2)}: out A-B {total:.4f}; " +
          ", ".join(f"tap {p[2]} passes {p[0]:.4f} (pass share {p[3]:.2f}), shows {p[1]:.4f}" for p in parts) + f"; plates here: {plates or 'none'}")
    top = max(parts, key=lambda p: max(p[0], p[1]))
    if top[1] >= top[0]:
        senders = top[4][1]
        print(f"  the shown light holds it: the link from tap {top[2]} sends {[(round(x, 3), k % 6, tuple(int(v) for v in coords(l, k // 6 - first(l)))) for x, k in senders]}")
        for x, k in senders:
            cc = np.array(coords(l, k // 6 - first(l))); Q = [q for q in VA.plates(l, cc) if q.k == k][0]
            print(f"   sender cell {tuple(int(v) for v in cc)} side {k % 6}: world {np.round(VA.world(l, cc, Q.p) + EYE, 2)}, normal {np.round(Q.n, 2)}, light A {VA.light(k):.3f} B {VB.light(k):.3f}")
        break
    cell = cell + np.array(top[2])
if not within(l, cell): print("  the path leaves the grid")
