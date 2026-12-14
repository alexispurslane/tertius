# filmboil.py <film dir>...: boil of a film's frames by region: each pixel's 3 x 3 blurred luminance (sRGB levels of the
# PNG, 0..255) less its centred running mean over 31 frames, RMS over frames 30..149, as a share of the region's mean.
import sys, glob, numpy as np
from PIL import Image
from scipy.ndimage import uniform_filter, uniform_filter1d
REGIONS = {'ceiling': (0, 260), 'walls': (260, 430), 'floor': (430, 720)}
for d in sys.argv[1:]:
    fr = np.stack([np.asarray(Image.open(p).convert('L'), dtype=np.float32) for p in sorted(glob.glob(f'{d}/*.png'))])
    fr = uniform_filter(fr, size=(1, 3, 3), mode='nearest')
    run = uniform_filter1d(fr, 31, axis=0, mode='nearest')
    dev = (fr - run)[30:150]
    print(d.split('films/')[-1], ' '.join(f'{k} {np.sqrt((dev[:, a:b] ** 2).mean()) / fr[30:150, a:b].mean():.4f}' for k, (a, b) in REGIONS.items()))
