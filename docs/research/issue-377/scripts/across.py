# across.py <dir> <seeds>: how well the light of one frame agrees across the reveal line, from the films of the light of
# the frame alone (f0-v0). Bands of 9 columns: young = x 1013-1021, old = x 1000-1008, rows y 380-600.
# Per film and span of frames after the turn: the spread over the frames of young, of old and of young less old, each
# after a straight line over the span is taken out (the real change of the light), and the correlation of young and old.
import sys, os, numpy as np
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from lib377 import strips
d, seeds = sys.argv[1], sys.argv[2].split(',')
def rest(x):
    t = np.arange(len(x)); return x - np.polyval(np.polyfit(t, x, 1), t)
spans = ((1, 15), (15, 30), (30, 60), (60, 180))
for kind in ("turn", "control"):
    acc = {sp: [] for sp in spans}
    for s in seeds:
        F = strips(f"{d}/f0-v0-{kind}-s{s}.mkv")[60:]
        y, o = F[:, 1013:1022].mean(1), F[:, 1000:1009].mean(1)
        for a, b in spans:
            ry, ro = rest(y[a:b]), rest(o[a:b])
            acc[(a, b)].append((ry.std(), ro.std(), (ry - ro).std(), np.corrcoef(ry, ro)[0, 1], (y[a:b] - o[a:b]).mean()))
    for sp in spans:
        v = np.array(acc[sp])
        print(f"{kind:8s} frames {sp[0]:3d}-{sp[1]-1:3d}: spread young {np.sqrt((v[:,0]**2).mean()):.2f}, old {np.sqrt((v[:,1]**2).mean()):.2f}, young less old {np.sqrt((v[:,2]**2).mean()):.2f}, correlation {v[:,3].mean():+.2f} | mean of young less old by seed " + " ".join(f"{x:+.2f}" for x in v[:, 4]))
