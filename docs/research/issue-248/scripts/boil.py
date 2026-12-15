# boil.py <take folder> ...: per film of each take (PNG frames <film>-NNNNNN.png), on display luma in gray levels (0-255):
#   boil  = mean |B_t - M_t| over pixels and frames, B the frame blurred by a Gaussian of 3 px, M_t its centred running
#           mean over 61 frames (frames 30 to N-31);
#   grain = the same without the blur;
#   level = mean luma.
# Prints one line per take and film.
import sys, glob, os, re, numpy as np
from PIL import Image
from scipy.ndimage import gaussian_filter
LUM = np.array([.2126, .7152, .0722], np.float32)
W = 30
for take in sys.argv[1:]:
    files = sorted(glob.glob(take + '/*.png'))
    films = {}
    for f in files:
        m = re.match(r'(.*)-(\d+)\.png$', os.path.basename(f))
        if m: films.setdefault(m.group(1), []).append(f)
    for name, fs in films.items():
        fs = sorted(fs)
        if len(fs) < 2 * W + 2:
            print(f'{take} {name}: {len(fs)} frames, too few'); continue
        L = np.stack([np.asarray(Image.open(f).convert('RGB'), np.float32) @ LUM for f in fs])
        B = np.stack([gaussian_filter(x, 3) for x in L])
        cs = np.cumsum(np.concatenate([np.zeros_like(L[:1]), L]), 0)
        csb = np.cumsum(np.concatenate([np.zeros_like(B[:1]), B]), 0)
        n = len(fs); t = np.arange(W, n - W)
        M = (cs[t + W + 1] - cs[t - W]) / (2 * W + 1)
        MB = (csb[t + W + 1] - csb[t - W]) / (2 * W + 1)
        boil = np.abs(B[t] - MB).mean(); grain = np.abs(L[t] - M).mean()
        print(f'{take} {name}: frames {n} level {L.mean():.2f} boil {boil:.4f} grain {grain:.4f}')
