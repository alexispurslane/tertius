# Tool code (#189): mean Rec. 709 luma in levels of 255 over the frame and named regions of each take.
#   regions.py <takes> <x0,y0,x1,y1:name;...> take...
import sys, numpy as np
from PIL import Image
takes, spec = sys.argv[1], sys.argv[2]
regions = {'frame': (0, 0, 1, 1)}
for r in filter(None, spec.split(';')):
    box, name = r.rsplit(':', 1)
    regions[name] = tuple(float(v) for v in box.split(','))
for t in sys.argv[3:]:
    a = np.asarray(Image.open(f'{takes}/{t}.png').convert('RGB'), dtype=np.float64)
    l = 0.2126 * a[..., 0] + 0.7152 * a[..., 1] + 0.0722 * a[..., 2]
    h, w = l.shape
    print(f'{t:22s} ' + '  '.join(f'{n} {l[int(y0*h):int(y1*h), int(x0*w):int(x1*w)].mean():6.2f}'
                                  for n, (x0, y0, x1, y1) in regions.items()))
