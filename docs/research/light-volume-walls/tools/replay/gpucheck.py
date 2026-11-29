import sys
sys.path.insert(0, "tools")
from replay import *
name = sys.argv[1]; v = Volume(name, "r1b"); R = Rules(v, "new")
for l in range(LEVELS - 1, -1, -1): R.sweep(l)
for spec in sys.argv[2:]:
    l, x, y, z, side = (int(t) for t in spec.split(","))
    cell = first(l) + cell_index(l, (x, y, z))
    print(f"{name} level {l} cell {(x, y, z)} face {side}: replay {R.lobe(l, np.array([x, y, z]), side):.5g} gpu {v.F[v.FILT + 4 * (cell * 12 + side)]:.5g}")
