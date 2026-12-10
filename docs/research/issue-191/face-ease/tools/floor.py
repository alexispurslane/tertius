# Tool code (#191): the near floor of the hand-off film, and the tile steps of each film against the others.
#   floor.py <dir> <film>...      each film is a folder <dir>/<film> of 1280 x 720 pngs; the first film is main
# A tile is one of 32 x 18. A step is popsnap.py's: the change into a frame less the mean change of the frames beside it.
# A tile step of film A over film B is at least 2 levels, and 1.5 levels above B's step in that tile within one frame.
import sys, glob, numpy as np
from PIL import Image
H, V = sys.argv[1], sys.argv[2:]
W = [.2126, .7152, .0722]
T = {}
for v in V:
    fs = sorted(glob.glob(f'{H}/{v}/*.png'))
    T[v] = np.array([(np.asarray(Image.open(f).convert('RGB'), float) @ W).reshape(18, 40, 32, 40).mean((1, 3)) for f in fs])
def step(t):
    c = np.diff(t, axis=0); s = np.zeros_like(t); s[1:-2] = c[1:-1] - (c[:-2] + c[2:]) / 2
    return s
near = lambda s: np.maximum(s, np.maximum(np.roll(s, 1, 0), np.roll(s, -1, 0)))
for t in ((16, 4), (16, 8), (14, 10)):
    for v in V: print('tile', t, v.ljust(7), 'frames 54 to 73:', ' '.join('%.1f' % x for x in T[v][54:74, t[0], t[1]]))
for v in V:
    m = T[v][:, 14:18].mean((1, 2)); s = step(m); o = np.argsort(-abs(s))[:8]
    print(v.ljust(7), 'floor mean, largest steps (into frame, levels):', [(int(k) + 1, round(float(s[k]), 2)) for k in o])
    print(v.ljust(7), 'floor mean, frames 56 to 76:', ' '.join('%.1f' % x for x in m[56:77]))
S = {v: abs(step(T[v])) for v in V}
for a in V:
    for b in V:
        if a != b:
            x, n = S[a], near(S[b]); e = (x >= 2) & (x >= n + 1.5); k = np.unravel_index(np.argmax(np.where(e, x - n, 0)), e.shape)
            print(f'{a} over {b}: {int(e.sum())} tile steps, {int(e[61:64].sum())} in frames 61 to 63, largest excess {float((x - n)[k]) if e.any() else 0:.1f} at {int(k[0])}; most in', [(int(f), int(e[f].sum())) for f in np.argsort(-e.sum((1, 2)), kind='stable')[:5]])
