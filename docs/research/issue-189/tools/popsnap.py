# Tool code (#189): the largest frame-to-frame step (pops.py's rule) within one frame of each snap, per region and film.
#   popsnap.py <snap frames comma list> <x0,y0,x1,y1:name;...> <dir>...
import sys, glob, numpy as np
from PIL import Image
snaps = [int(v) for v in sys.argv[1].split(',')]
regions = {}
for r in filter(None, sys.argv[2].split(';')):
    box, name = r.rsplit(':', 1)
    regions[name] = tuple(float(v) for v in box.split(','))
print('film      region       ' + ' '.join(f'snap{f:>4d}' for f in snaps) + '   largest elsewhere')
for d in sys.argv[3:]:
    files = sorted(glob.glob(f'{d}/cockpit-*.png'))
    lum = []
    for f in files:
        a = np.asarray(Image.open(f).convert('RGB'), dtype=np.float64)
        lum.append(0.2126 * a[..., 0] + 0.7152 * a[..., 1] + 0.0722 * a[..., 2])
    for n, (x0, y0, x1, y1) in regions.items():
        s = np.array([l[int(y0*l.shape[0]):int(y1*l.shape[0]), int(x0*l.shape[1]):int(x1*l.shape[1])].mean() for l in lum])
        c = np.diff(s)
        step = np.zeros(len(s))
        step[1:-2] = np.abs(c[1:-1] - (c[:-2] + c[2:]) / 2)
        near = set()
        cells = []
        for f in snaps:
            w = range(max(0, f - 1), min(len(s), f + 2))
            near.update(w)
            cells.append(max(step[i] for i in w))
        other = max(v for i, v in enumerate(step) if i not in near)
        print(f'{d.rsplit("/",1)[1]:9s} {n:12s} ' + ' '.join(f'{v:8.2f}' for v in cells) + f'   {other:8.2f}')
