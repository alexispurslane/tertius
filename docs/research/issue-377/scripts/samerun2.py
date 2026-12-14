# samerun2.py <dir> <seeds>: per seed, does the control's picture with histories (h-v0-control) follow the running mean
# of 48 frames of the light of the frame alone of its own seed (f0-v0-control)? Each series first loses the mean over
# the seeds, frame by frame, which takes out the real change of the light. The table gives the correlation of the
# picture's rest at seed i (rows) with the running mean's rest at seed j (columns), frames 60 to 299 of the caches.
# One run seen twice gives a diagonal near 1.
import sys, os, numpy as np
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from lib377 import strips
d, seeds = sys.argv[1], sys.argv[2].split(',')
for lo, hi, name in ((1013, 1022, "9 columns"), (1030, 1280, "revealed part"), (760, 1000, "kept part")):
    h, r = [], []
    for s in seeds:
        F, H = strips(f"{d}/f0-v0-control-s{s}.mkv"), strips(f"{d}/h-v0-control-s{s}.mkv")
        f = F[:, lo:hi].mean(1)
        r.append(np.array([f[t - 47:t + 1].mean() for t in range(60, 300)])); h.append(H[60:300, lo:hi].mean(1))
    h, r = np.array(h), np.array(r)
    h -= h.mean(0); r -= r.mean(0)
    print(name)
    for i, s in enumerate(seeds):
        print(f"  picture seed {s:>4s}: " + " ".join(f"{np.corrcoef(h[i], r[j])[0, 1]:+.2f}" for j in range(len(seeds))) + f"   spread of the rest: picture {h[i].std():.2f}, running mean {r[i].std():.2f}")
