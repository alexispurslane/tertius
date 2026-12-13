# crossing.py <prefix> <first> <last> [seeds...]: the grain and the step of each film frame of the boarding takes
# <prefix>-s<seed>/board-NNNNNN.png, in levels of 8-bit luma (0.2126 R + 0.7152 G + 0.0722 B).
#
# M_t = the mean over the seeds of frame t. The seeds differ only in the noise of their random draws, so M_t stands for
#   each pixel's expected value at tick t, and a seed's deviation from it is that seed's noise.
# grain = the mean over pixels and seeds of |L_s,t - M_t|. mottle = the same after a Gaussian blur of 4 px (sigma), which
#   leaves out the jittered edges' one-pixel differences and keeps the probes' blotches. floor = mottle over the rows from
#   60% of the height down (the floor around the walker). mottle99 = the 99th percentile of the per-pixel mottle.
# step (#102's measure) = M_t less M_t-1 warped onto it by optical flow (Farneback, from t to t-1), both blurred by a
#   Gaussian of sigma 1.5% of the height; the largest and the mean absolute value, 5% border left out.
import sys, os
import cv2, numpy as np

prefix, first, last = sys.argv[1], int(sys.argv[2]), int(sys.argv[3])
seeds = sys.argv[4:] or ["0", "37", "101", "211", "503"]


def luma(path):
    im = cv2.imread(path, cv2.IMREAD_COLOR)
    if im is None:
        raise SystemExit(f"missing {path}")
    im = im.astype(np.float32)
    return 0.0722 * im[..., 0] + 0.7152 * im[..., 1] + 0.2126 * im[..., 2]


def frames(t):
    return np.stack([luma(os.path.join(f"{prefix}-s{s}", f"board-{t:06d}.png")) for s in seeds])


prev = frames(first - 1).mean(axis=0)
h, w = prev.shape
sigma = 0.015 * h
m = int(0.05 * h)
gx, gy = np.meshgrid(np.arange(w, dtype=np.float32), np.arange(h, dtype=np.float32))
print("frame grain mottle mottle99 floor stepmax stepmean")
for t in range(first, last + 1):
    stack = frames(t)
    mean = stack.mean(axis=0)
    grain = np.abs(stack - mean).mean()
    blurred = np.stack([cv2.GaussianBlur(s, (0, 0), 4) for s in stack])
    mot = np.abs(blurred - blurred.mean(axis=0)).mean(axis=0)
    a = np.clip(mean, 0, 255).astype(np.uint8)
    b = np.clip(prev, 0, 255).astype(np.uint8)
    flow = cv2.calcOpticalFlowFarneback(a, b, None, 0.5, 4, 21, 3, 5, 1.1, 0)
    warped = cv2.remap(prev, gx + flow[..., 0], gy + flow[..., 1], cv2.INTER_LINEAR, borderMode=cv2.BORDER_REPLICATE)
    diff = np.abs(cv2.GaussianBlur(mean, (0, 0), sigma) - cv2.GaussianBlur(warped, (0, 0), sigma))[m:h - m, m:w - m]
    print(f"{t} {grain:.3f} {mot.mean():.3f} {np.percentile(mot, 99):.2f} {mot[int(0.6 * h):].mean():.3f}"
          f" {diff.max():.2f} {diff.mean():.3f}", flush=True)
    prev = mean
