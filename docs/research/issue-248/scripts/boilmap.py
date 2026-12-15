# boilmap.py <cone take> <point take> <film> <out.png>: each pixel's boil (|blurred luma - its centered running mean|,
# mean over the frames) for cone (left) and point (right), on one scale, with a frame of each above.
import sys, glob, numpy as np
from PIL import Image
from scipy.ndimage import gaussian_filter, uniform_filter1d
def load(take, film):
    fs = sorted(glob.glob(f'{take}/{film}-*.png'))
    a = np.stack([np.asarray(Image.open(f).convert('RGB'), np.float32) for f in fs])
    return a
def boil(a, win):
    L = a @ np.array([.2126, .7152, .0722], np.float32)
    B = np.stack([gaussian_filter(x, 3) for x in L])
    M = uniform_filter1d(B, win, axis=0, mode='nearest')
    h = win // 2
    return np.abs(B - M)[h:len(B) - h].mean(0), a[len(a) // 2]
c, p = load(sys.argv[1], sys.argv[3]), load(sys.argv[2], sys.argv[3])
win = min(61, (len(c) // 2) * 2 - 1)
bc, fc = boil(c, win); bp, fp = boil(p, win)
top = max(np.percentile(bc, 99.5), np.percentile(bp, 99.5))
def heat(b):
    x = np.clip(b / top, 0, 1)
    return np.stack([x * 255, x ** 2 * 255, x ** 4 * 120], -1).astype(np.uint8)
img = np.concatenate([np.concatenate([fc, fp], 1).astype(np.uint8), np.concatenate([heat(bc), heat(bp)], 1)], 0)
Image.fromarray(img).resize((img.shape[1] // 2, img.shape[0] // 2)).save(sys.argv[4])
print(sys.argv[3], 'window', win, 'boil cone', bc.mean(), 'point', bp.mean(), 'scale top', top)
