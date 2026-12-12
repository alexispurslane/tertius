# step_masked.py <dir> first last margin x0 y0 x1 y1: the step of ../issue-237/step.py with the box (x0,y0)-(x1,y1) left out, for a
# walker whose moving limbs and shadow defeat the optical flow. The step of frame t is
# frame t less frame t-1 warped onto it by optical flow (Farneback, from t to t-1), both blurred by a Gaussian of sigma
# 1.5% of the height, in levels of 8-bit luma (0.2126 R + 0.7152 G + 0.0722 B). Prints per frame: the largest step, its
# pixel, and the mean absolute step.
import sys, glob, os
import cv2, numpy as np
d = sys.argv[1]
files = sorted(glob.glob(os.path.join(d, "*.png")))
first = int(sys.argv[2]) if len(sys.argv) > 2 else 1
last = int(sys.argv[3]) if len(sys.argv) > 3 else len(files) - 1
margin = float(sys.argv[4]) if len(sys.argv) > 4 else 0.0  # fraction of the height left out at each edge
box = [int(v) for v in sys.argv[5:9]]
def luma(f):
    im = cv2.imread(f, cv2.IMREAD_COLOR).astype(np.float32)
    return 0.0722 * im[..., 0] + 0.7152 * im[..., 1] + 0.2126 * im[..., 2]
prev = luma(files[first - 1])
h, w = prev.shape
sigma = 0.015 * h
gx, gy = np.meshgrid(np.arange(w, dtype=np.float32), np.arange(h, dtype=np.float32))
for t in range(first, last + 1):
    cur = luma(files[t])
    a = np.clip(cur, 0, 255).astype(np.uint8)
    b = np.clip(prev, 0, 255).astype(np.uint8)
    flow = cv2.calcOpticalFlowFarneback(a, b, None, 0.5, 4, 21, 3, 5, 1.1, 0)
    warped = cv2.remap(prev, gx + flow[..., 0], gy + flow[..., 1], cv2.INTER_LINEAR, borderMode=cv2.BORDER_REPLICATE)
    diff = cv2.GaussianBlur(cur, (0, 0), sigma) - cv2.GaussianBlur(warped, (0, 0), sigma)
    m = int(margin * h)
    full = np.abs(diff); full[box[1]:box[3], box[0]:box[2]] = 0
    ad = full[m:h - m, m:w - m]
    y, x = np.unravel_index(np.argmax(ad), ad.shape)
    print(f"{t} max {ad.max():.1f} at ({x + m},{y + m}) mean {ad.mean():.2f}")
    prev = cur
