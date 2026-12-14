# table.py <start> <dir> <variant> <seeds comma list>: for films <dir>/<variant>-{turn,control}-s<seed>.mkv, by windows of
# frames after the turn at frame <start>, in display levels of 255 (luma, y 380-600):
#   the seam step = (x 1025-1065 minus x 965-1005) of turn minus control at the same seed, per seed and its mean;
#   the revealed region (x 1030-1280) and the kept region (x 760-1000), turn minus control, per seed and its mean;
#   the control's pair-to-pair spread of the same three numbers: for each pair of seeds, control minus control, and the
#   largest size over the pairs.
import sys, os, itertools, numpy as np
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from measure_lib import strips, W
start, d, variant = int(sys.argv[1]), sys.argv[2], sys.argv[3]
seeds = sys.argv[4].split(",")
def three(diff):
    diff = diff[60:]
    return {"seam step": diff[:, 1025:1065].mean(1) - diff[:, 965:1005].mean(1),
            "revealed": diff[:, 1030:1280].mean(1), "kept": diff[:, 760:1000].mean(1)}
T = {s: strips(f"{d}/{variant}-turn-s{s}.mkv", start) for s in seeds}
C = {s: strips(f"{d}/{variant}-control-s{s}.mkv", start) for s in seeds}
head = f"{'':34s}" + " ".join(f"{f'{a}-{b-1}':>8s}" for a, b in W)
print(f"== {variant} ==\n{head}")
rows = {s: three(T[s] - C[s]) for s in seeds}
for name in ("seam step", "revealed", "kept"):
    for s in seeds:
        print(f"{name:10s} turn-control seed {s:>4s}    " + " ".join(f"{rows[s][name][a:b].mean():+8.2f}" for a, b in W))
    print(f"{name:10s} mean over seeds           " + " ".join(f"{np.mean([rows[s][name][a:b].mean() for s in seeds]):+8.2f}" for a, b in W))
    print(f"{name:10s} largest size over seeds   " + " ".join(f"{np.max([abs(rows[s][name][a:b].mean()) for s in seeds]):8.2f}" for a, b in W))
    pairs = [three(C[p] - C[q])[name] for p, q in itertools.combinations(seeds, 2)]
    if pairs:
        print(f"{name:10s} control pairs, largest    " + " ".join(f"{np.max([abs(p[a:b].mean()) for p in pairs]):8.2f}" for a, b in W))
        print(f"{name:10s} control pairs, rms        " + " ".join(f"{np.sqrt(np.mean([p[a:b].mean() ** 2 for p in pairs])):8.2f}" for a, b in W))
