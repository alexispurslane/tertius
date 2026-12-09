# Tool code (#189): pops in a walk film. For each region, the mean Rec. 709 luma (levels of 255) of every frame, and
# the frames whose change departs from the mean of the two changes beside it by more than a threshold (the snap rule
# of LightVolumeRenderTests.StepAt, applied to every frame).   pops.py <threshold> <x0,y0,x1,y1:name;...> <dir>...
import sys, glob, numpy as np
from PIL import Image
thr, spec, dirs = float(sys.argv[1]), sys.argv[2], sys.argv[3:]
regions = {}
for r in filter(None, spec.split(';')):
    box, name = r.rsplit(':', 1)
    regions[name] = tuple(float(v) for v in box.split(','))
for d in dirs:
    files = sorted(glob.glob(f'{d}/cockpit-*.png'))
    series = {n: [] for n in regions}
    for f in files:
        a = np.asarray(Image.open(f).convert('RGB'), dtype=np.float64)
        l = 0.2126 * a[..., 0] + 0.7152 * a[..., 1] + 0.0722 * a[..., 2]
        h, w = l.shape
        for n, (x0, y0, x1, y1) in regions.items():
            series[n].append(l[int(y0*h):int(y1*h), int(x0*w):int(x1*w)].mean())
    for n, s in series.items():
        s = np.array(s); c = np.diff(s)
        step = np.abs(c[1:-1] - (c[:-2] + c[2:]) / 2)
        pops = [(i + 1, round(float(v), 2)) for i, v in enumerate(step) if v > thr]
        print(f'{d.rsplit("/",1)[1]:10s} {n:12s} frames {len(s)} mean {s.mean():6.1f} largest step {step.max():5.2f} '
              f'steps over {thr}: {len(pops)} {pops[:12]}')
