# simA.py <dir> <seeds comma list> [reach] [fade]: an offline model of design 1 of #377 (the old neighbors' ratio), in
# display levels, on the column means of the rows y 380-600.
# Films: <dir>/f0-v0-turn-s<seed>.mkv (the light of each frame alone) and <dir>/h-v0-{turn,control}-s<seed>.mkv (the
# picture with the histories). The model takes the light of the frame from the first film and the old histories from
# the second. Two builds of the same code can differ in the fast part of the noise (README, "Two builds"), so a row of
# one seed is one draw of the model, and only the rms over the seeds compares with the film's.
# The model rebuilds the history of each revealed column (x >= 1012) from the turn at frame 60 of the caches:
#   plain: the mean of its frames' light: a new history without any match, as on main before #373;
#   ratio: the mean of its frames' light, each times gain ** share, where
#     gain  = (the old columns' picture of the last frame) / (the old columns' light of this frame), both pooled over the
#             kept columns x < 1010 with a Gaussian of `reach` columns around the column,
#     share = exp(-distance to the line / fade) * (1 - age / 48): how much of the old columns' noise the column
#             shares, less as the history ages.
# It prints the edge step (x 1013-1021 less x 1000-1008) and the seam step (x 1025-1065 less x 965-1005) of the turn's
# film less the control's, by window, for the real film, the plain model and the ratio model.
import sys, os, itertools, numpy as np
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from lib377 import strips, W
d, seeds = sys.argv[1], sys.argv[2].split(',')
reach = float(sys.argv[3]) if len(sys.argv) > 3 else 24.0
fade = float(sys.argv[4]) if len(sys.argv) > 4 else 65.0
LINE = 1011
old = np.arange(0, 1010)
young = np.arange(1012, 1280)
pool = np.exp(-0.5 * ((young[:, None] - old[None, :]) / reach) ** 2)

def model(F, H, ratio):
    out = H.copy()
    total = np.zeros(len(young))
    for n, t in enumerate(range(60, 300), start=1):
        light = F[t, young].astype(np.float64)
        if ratio:
            gain = (pool @ H[t - 1, old]) / (pool @ F[t, old])
            share = np.exp(-(young - LINE) / fade) * max(0.0, 1.0 - n / 48.0)
            light = light * gain ** share
        if n <= 48:
            total += light
            out[t, young] = total / n
        else:
            out[t, young] = out[t - 1, young] + (light - out[t - 1, young]) / 48.0
    return out

def steps(a):
    return a[:, 1013:1022].mean(1) - a[:, 1000:1009].mean(1), a[:, 1025:1065].mean(1) - a[:, 965:1005].mean(1)

rows = {}
for s in seeds:
    F = strips(f"{d}/f0-v0-turn-s{s}.mkv"); H = strips(f"{d}/h-v0-turn-s{s}.mkv"); C = strips(f"{d}/h-v0-control-s{s}.mkv")
    ce, cs = steps(C)
    for name, a in (("film", H), ("plain", model(F, H, False)), ("ratio", model(F, H, True))):
        e, sm = steps(a)
        rows[(name, s)] = ((e - ce)[60:], (sm - cs)[60:])
head = " ".join(f"{f'{a}-{b-1}':>8s}" for a, b in W)
print(f"reach {reach:g} columns, fade {fade:g} columns\n{'':34s}{head}")
for k, label in ((0, "edge step"), (1, "seam step")):
    for name in ("film", "plain", "ratio"):
        for s in seeds:
            print(f"{label} {name:5s} seed {s:>4s}          " + " ".join(f"{rows[(name, s)][k][a:b].mean():+8.2f}" for a, b in W))
        r = np.array([[rows[(name, s)][k][a:b].mean() for a, b in W] for s in seeds])
        print(f"{label} {name:5s} rms over seeds     " + " ".join(f"{x:8.2f}" for x in np.sqrt((r ** 2).mean(0))))
    cs = [steps(strips(f"{d}/h-v0-control-s{s}.mkv"))[k][60:] for s in seeds]
    pr = np.array([[(p - q)[a:b].mean() for a, b in W] for p, q in itertools.combinations(cs, 2)])
    if len(pr):
        print(f"{label} control pairs, largest   " + " ".join(f"{x:8.2f}" for x in np.abs(pr).max(0)))
        print(f"{label} control pairs, rms       " + " ".join(f"{x:8.2f}" for x in np.sqrt((pr ** 2).mean(0))))
