"""AWashAlongAWall at 0.25 m: the mean red lobe of the receiver's +z faces under x 0.6 to 1.6 cells, |y| < 1.5 cells."""
import sys, time
sys.path.insert(0, "tools")
from replay import *
combos = [tuple(x.split("/")) for x in sys.argv[1].split(",")]
for rule, ext in combos:
    v = Volume("wash", ext); R = Rules(v, rule); t = time.time()
    for l in (2, 1, 0): R.sweep(l)
    corner, w = v.grid(0); vals = []; gpu = []
    for x in np.arange(0.65, 1.6, 0.1):
        for y in np.arange(-1.45, 1.5, 0.1):
            c = np.floor((np.array([x * 0.25, y * 0.25, -4.32 * 0.25 + 0.001]) - corner) / w).astype(int)
            vals.append((tuple(c), None))
    cells = sorted(set(c for c, _ in vals)); lobes = {c: R.lobe(0, np.array(c), 4) for c in cells}
    mean = np.mean([lobes[c] for c, _ in vals])
    gmean = np.mean([v.F[v.FILT + 4 * ((first(0) + cell_index(0, c)) * 12 + 4)] for c, _ in vals])
    print(f"wash {rule}/{ext}: mean red lobe {mean:.4g} over cells {cells[0]}..{cells[-1]} (gpu R1 build {gmean:.4g}) {time.time() - t:.0f} s", flush=True)
