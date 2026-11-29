import sys
sys.path.insert(0, "tools")
from replay import *
name, l = sys.argv[1], int(sys.argv[2]); cells = [np.array([int(x) for x in a.split(",")]) for a in sys.argv[3:]]
for ext in ("estimate", "r1"):
    v = Volume(name, ext)
    print("==", ext)
    for c in cells:
        for P in v.plates(l, c):
            print(f"  cell {tuple(c)} side {P.k % 6}: point {P.p.round(3)} axis {P.axis} ext {P.ext.round(3)} cover {P.cover:.3f} area {P.area.round(3)}")
