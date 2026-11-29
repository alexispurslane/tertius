import sys, time
sys.path.insert(0, "tools")
from replay import *
name, level, cx, cy, cz, side = sys.argv[1], int(sys.argv[2]), int(sys.argv[3]), int(sys.argv[4]), int(sys.argv[5]), int(sys.argv[6])
v = Volume(name, "estimate"); R = Rules(v, "old"); t = time.time()
for l in range(LEVELS - 1, level - 1, -1):
    R.sweep(l); print(f"swept level {l} in {time.time() - t:.0f} s", flush=True)
c = (cx, cy, cz); cell = first(level) + cell_index(level, c)
print("replay", R.lobe(level, c, side), "gpu", v.F[v.FILT + 4 * (cell * 12 + side)])
