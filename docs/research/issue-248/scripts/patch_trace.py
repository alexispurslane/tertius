# patch_trace.py <patch> <paths> [NOPLANET|NOSUN]: ceil.py of #242 for any orbit patch of patches.py, scaled to the
# dump's 1280 x 720. Prints the trace's indirect E/pi by bounce. Env: S, TOOLS.
import sys, os, numpy as np
sys.path.insert(0, os.environ['TOOLS'])
from common import Dump, trace, points
P = {'floor': (300, 380, 660, 500), 'back wall': (380, 205, 580, 280), 'ceiling': (330, 40, 630, 120)}
x0, y0, x1, y1 = [round(v * 4 / 3) for v in P[sys.argv[1]]]
d = Dump('orbitcabin')
ys, xs = np.meshgrid(np.arange(y0, y1, 12), np.arange(x0, x1, 12), indexing='ij'); ys, xs = ys.ravel(), xs.ravel()
env = {sys.argv[3]: '1'} if len(sys.argv) > 3 else {}
tag = sys.argv[1].replace(' ', '') + ''.join(env)
o = trace('orbitcabin', 'irr', points(d, ys, xs), tag, int(sys.argv[2]), **env).reshape(-1, 16)
ok = (o[:, 9]**2 + o[:, 10]**2 + o[:, 11]**2 > 0) & np.isfinite(o).all(1)
o = o[ok]
print(sys.argv[1], env, 'points', ok.sum(), 'normal y mean %.2f' % o[:, 10].mean())
print('all %.4f se %.4f  one surface %.4f  up to two %.4f  later %.4f  direct %.4f' % (
    o[:, 0].mean(), np.sqrt((o[:, 1]**2).sum()) / len(o), o[:, 2].mean(), o[:, 3].mean(), o[:, 0].mean() - o[:, 2].mean(),
    o[:, 12].mean()))
