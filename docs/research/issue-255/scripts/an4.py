# an4.py <S>: the resolve's sample and the precise history on the terminal floor, main (#252) against the fix, frames 70 to 81.
import sys, numpy as np
src = open(f'{sys.argv[1]}/h255/an1.py').read().split("M = [mask")[0]
exec(src.replace("D = {'main': f'{S}/h255/d/main', 'U': f'{S}/h255/d/U'}", "D = {'main': f'{S}/h255/d/main', 'U': f'{S}/h255/d/U', 'F': f'{S}/h255/d/F'}"))
M = [mask(f) for f in F]
for t in ['U', 'F']:
    s = []; h = []; g = []
    for i, f in enumerate(F):
        R = rd(t, 'sample', f, 4)[..., :3] @ LUM; Q = rd(t, 'slow', f, 4)[..., :3] @ LUM
        s.append(R[M[i]].mean()); h.append(Q[M[i]].mean()); g.append(np.abs(R - box(R) / 25)[M[i]].mean())
    print(f'{t}: sample mean {np.mean(s):7.3f} grain {np.mean(g):7.3f} ({np.mean(g) / np.mean(s):5.3f})  precise history mean {np.mean(h):7.3f}  history / sample {np.mean(h) / np.mean(s):5.3f}')
