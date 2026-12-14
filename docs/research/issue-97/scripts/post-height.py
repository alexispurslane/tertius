import sys, numpy as np
from PIL import Image
# Each frame: the visible height in pixels of the nearest post (red rows in x 440..600, y 400..560).
d = sys.argv[1]
for i in range(210):
    a = np.asarray(Image.open(f"{d}/globe-{i:06d}.png").convert("RGB")).astype(int)[400:560, 440:600]
    red = (a[..., 0] > a[..., 1] + 50) & (a[..., 0] > 120)
    rows = np.nonzero(red.sum(axis=1) >= 2)[0]
    print(i, rows.min() + 400, rows.max() + 400, rows.max() - rows.min() + 1)
