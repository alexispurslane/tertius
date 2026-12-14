# bar.py <dir> <variant> <seeds comma list>: the measures of #377's bar for films <dir>/<variant>-{turn,control}-s<seed>.mkv,
# in display levels, rows y 380-600, by windows of frames after the turn. Each measure is the turn's film less the
# control's at the same seed. "pairs" is the same measure between the controls of two seeds: its largest size and rms.
#   revealed = x 1030-1280; kept = x 760-1000; edge step = x 1013-1021 less x 1000-1008;
#   seam step = x 1025-1065 less x 965-1005; blotch = spread over the 8 x 8 blocks of x 1032-1280, y 376-600, mean removed.
# A value marked * is outside the largest pair of controls of its window.
import sys, os, itertools, numpy as np
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from lib377 import strips, blocks, W
d, variant, seeds = sys.argv[1], sys.argv[2], sys.argv[3].split(',')
T = {s: strips(f"{d}/{variant}-turn-s{s}.mkv") for s in seeds}
C = {s: strips(f"{d}/{variant}-control-s{s}.mkv") for s in seeds}
def measures(a):
    a = a[60:]
    return {"revealed": a[:, 1030:1280].mean(1), "kept": a[:, 760:1000].mean(1),
            "edge step": a[:, 1013:1022].mean(1) - a[:, 1000:1009].mean(1),
            "seam step": a[:, 1025:1065].mean(1) - a[:, 965:1005].mean(1)}
rows = {s: measures(T[s] - C[s]) for s in seeds}
pairs = [measures(C[p] - C[q]) for p, q in itertools.combinations(seeds, 2)]
print(f"== {variant} ==\n{'':28s}" + " ".join(f"{f'{a}-{b-1}':>9s}" for a, b in W))
for name in ("revealed", "kept", "edge step", "seam step"):
    big = [max(abs(p[name][a:b].mean()) for p in pairs) for a, b in W]
    for s in seeds:
        v = [rows[s][name][a:b].mean() for a, b in W]
        print(f"{name:10s} seed {s:>4s}        " + " ".join(f"{x:+8.2f}{'*' if abs(x) > g else ' '}" for x, g in zip(v, big)))
    r = np.array([[rows[s][name][a:b].mean() for a, b in W] for s in seeds])
    print(f"{name:10s} rms over seeds   " + " ".join(f"{x:8.2f} " for x in np.sqrt((r ** 2).mean(0))))
    print(f"{name:10s} pairs, largest   " + " ".join(f"{x:8.2f} " for x in big))
    print(f"{name:10s} pairs, rms       " + " ".join(f"{np.sqrt(np.mean([p[name][a:b].mean() ** 2 for p in pairs])):8.2f} " for a, b in W))
def blotch(a):
    a = a[60:, 47:75, 129:160]
    return (a - a.mean((1, 2), keepdims=True)).std((1, 2))
BT = {s: blocks(f"{d}/{variant}-turn-s{s}.mkv") for s in seeds}
BC = {s: blocks(f"{d}/{variant}-control-s{s}.mkv") for s in seeds}
bp = [blotch(BC[p] - BC[q]) for p, q in itertools.combinations(seeds, 2)]
big = [max(p[a:b].mean() for p in bp) for a, b in W]
for s in seeds:
    v = [blotch(BT[s] - BC[s])[a:b].mean() for a, b in W]
    print(f"{'blotch':10s} seed {s:>4s}        " + " ".join(f"{x:8.2f}{'*' if x > g else ' '}" for x, g in zip(v, big)))
print(f"{'blotch':10s} pairs, largest   " + " ".join(f"{x:8.2f} " for x in big))
print(f"{'blotch':10s} pairs, mean      " + " ".join(f"{np.mean([p[a:b].mean() for p in bp]):8.2f} " for a, b in W))
