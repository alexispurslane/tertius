import sys
sys.path.insert(0, "tools")
from replay import *
name, l = sys.argv[1], int(sys.argv[2])
for ext in ("estimate", "r1"):
    v = Volume(name, ext); print("==", ext)
    for i in range(side_of(l) ** 3):
        c = np.array(coords(l, i))
        for P in v.plates(l, c):
            src = v.W[v.SURF + 16 * P.k + 8: v.SURF + 16 * P.k + 11].view(np.float32)[0]
            if src > 0 and v.light(P.k) > 1:
                print(f"  cell {tuple(c)} side {P.k % 6}: point {P.p.round(3)} ext {P.ext.round(3)} cover {P.cover:.3f} area {P.area.round(3)} light {v.light(P.k):.3g}")
