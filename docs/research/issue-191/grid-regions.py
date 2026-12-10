# RESEARCH #191, tool code: the diffuse read's parts in #91's regions, from grid-readout.py's takes.
#   grid-regions.py <takes dir> take...   (each take is <name>.png at --exposure 0, bloom off)
# Prints per region: the map's mean weight in the diffuse read, and the mean field and map diffuse light (scene units).
import sys, os, numpy as np
sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', 'issue-189', 'tools'))
from readout import decode
E = lambda v: 2 ** ((v - 0.5) * 16 - 6)
REGIONS = {'frame': (0, 0, 1, 1), 'tl': (0, .05, .2, .4), 'tr': (.8, .05, 1, .4), 'floor': (.3, .7, .7, 1)}
takes = sys.argv[1]
for t in sys.argv[2:]:
    m = decode(f'{takes}/{t}.png')
    h, w = m.shape[:2]
    cells = []
    for n, (x0, y0, x1, y1) in REGIONS.items():
        r = m[int(y0 * h):int(y1 * h), int(x0 * w):int(x1 * w)]
        f, mp = E(r[..., 1]), E(r[..., 2])
        f[r[..., 1] < 0.03] = 0; mp[r[..., 2] < 0.03] = 0
        cells.append(f'{n} w {r[..., 0].mean():.3f} field {f.mean():.4f} map {mp.mean():.4f}')
    print(f'{t:16s} ' + ' | '.join(cells))
