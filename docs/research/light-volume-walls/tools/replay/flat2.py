"""Research tool code of #47: the side lobes that the corner pixel of OutputDitherTests' flat view reads (its reflected
direction weighs the -x and +y lobes), under main's rule and under (e), against the GPU's filtered lobes."""
import sys, os
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from replay import *
cells = {2: [(4, 11, 5), (4, 11, 4), (5, 11, 5), (8, 8, 5)], 1: [(1, 12, 0), (1, 12, 1), (8, 8, 0)]}
def gpu(v, l, c, side, spec=False):
    i = first(l) + cell_index(l, c); o = v.FILT + 4 * (i * 12 + (6 if spec else 0) + side); return float(v.F[o])
for rule, ext in (("main", "estimate"), ("col", "r1b")):
    v = Volume("flat", ext); R = Rules(v, rule)
    for l in (2, 1): R.sweep(l)
    for l, cs in cells.items():
        for c in cs:
            print(f"{rule}: level {l} cell {c}: " + ", ".join(f"side {s} replay {R.lobe(l, c, s):.4f} gpu {gpu(v, l, c, s):.4f} gpu-spec {gpu(v, l, c, s, True):.4f}" for s in (1, 2, 4, 5)), flush=True)
