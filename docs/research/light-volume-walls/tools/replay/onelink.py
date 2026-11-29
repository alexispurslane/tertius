import sys
sys.path.insert(0, "tools")
from replay import *
name, l = sys.argv[1], int(sys.argv[2]); c = np.array([int(t) for t in sys.argv[3].split(",")]); off = np.array([int(t) for t in sys.argv[4].split(",")])
v = Volume(name, "r1b"); frm = off + REF; at = REF.copy()
for q in box(np.minimum(off, 0), np.maximum(off, 0)):
    for P in v.plates(l, c + q):
        a, b = frm - q, at - q; s, t = stopped(P, a, b)
        sa = float(a @ P.n) - P.offset; sb = float(b @ P.n) - P.offset
        hit = a + (sa / (sa - sb)) * (b - a) if sa != sb else None
        print(f"cell {tuple(c + q)} side {P.k % 6}: point {P.p.round(4)} n {P.n.round(3)} ext {P.ext.round(4)} cover {P.cover:.3f} | a-side {sa:+.4f} b-side {sb:+.4f} hit {None if hit is None else hit.round(4)} stopped {s:.3f}")
