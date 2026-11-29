"""The coarse receiver's red lobe in ANeutralNeighbour's two scenes: the receiver's +z face at x 0, y 0, z -2.96."""
import sys, time
sys.path.insert(0, "tools")
from replay import *
combos = [tuple(x.split("/")) for x in sys.argv[1].split(",")]
for name in ("strips1", "strips2"):
    for rule, ext in combos:
        v = Volume(name, ext); R = Rules(v, rule); t = time.time()
        R.sweep(2); R.sweep(1)
        corner, w = v.grid(1); c = np.floor((np.array([0, 0, -2.96]) - corner) / w).astype(int)
        cell = first(1) + cell_index(1, c); val = R.lobe(1, c, 4)
        print(f"{name} {rule}/{ext}: receiver cell {tuple(c)} +z lobe red {val:.4g} (gpu now {v.F[v.FILT + 4 * (cell * 12 + 4)]:.4g}) {time.time() - t:.0f} s", flush=True)
