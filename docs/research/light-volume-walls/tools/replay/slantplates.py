import sys
sys.path.insert(0, "tools")
from replay import *
v = Volume("wash-slanted", "r1b"); shares = []
corner, w = v.grid(0)
for i in range(side_of(0) ** 3):
    c = np.array(coords(0, i))
    for P in v.plates(0, c):
        if v.light(P.k) > 1 and P.n[0] < -0.5:
            shares.append(min(1, abs(P.area[P.axis])))
            if tuple(c[2:]) == (8,) and len(shares) < 400 and c[1] in (7, 8):
                print(f"cell {tuple(c)}: point {P.p.round(3)} n {P.n.round(3)} area share {min(1, abs(P.area[P.axis])):.3f} ext {P.ext.round(2)}")
s = np.array(shares)
print(f"{len(s)} lit plates of the wall: area share mean {s.mean():.3f}, median {np.median(s):.3f}, share of plates under 0.75: {(s < 0.75).mean():.2f}")
