import sys, numpy as np
exec(open(f'{sys.argv[1]}/h255/an3.py').read().split("names = {")[0])
bit = int(sys.argv[2], 0)
for d in ['main', 'U']:
    fr = []; L = []
    for f in F:
        m = mask(f); p = rd(d, 'plan', f, 1)[..., 0].astype(np.uint32) if rd.__code__ else None
        fr.append(((p & bit) != 0)[m].mean())
        L.append(rd(d, 'slow', f, 4)[..., 3][m])
    L = np.concatenate(L)
    print(f'{d:5s} pixels with their own reflection ray {np.mean(fr):5.2f}   history under 8 frames {np.mean(L < 8):5.2f}')
