# films.py <main dir> <branch dir> <out prefix>: frame-by-frame compare of one film's PNGs from two trees.
# Prints the frame count, the frames with any change, the frames with at least 20 pixels changed by more than 8 levels
# (of 255, in any channel), the largest change and the mean change. Writes <out prefix>-diff.png for the frame with the
# most such pixels: main | branch | |difference| x 8, at full size, cropped to the changed pixels' box plus 32 px.
import sys, glob, os, numpy as np
from PIL import Image
a_dir, b_dir, out = sys.argv[1:4]
names = sorted(os.path.basename(p) for p in glob.glob(f'{a_dir}/*.png'))
anyc = big = 0
best = (0, None)
maxd = 0
means = []
for n in names:
    a = np.asarray(Image.open(f'{a_dir}/{n}').convert('RGB')).astype(np.int16)
    b = np.asarray(Image.open(f'{b_dir}/{n}').convert('RGB')).astype(np.int16)
    d = np.abs(a - b).max(2)
    means.append(d.mean())
    maxd = max(maxd, int(d.max()))
    if d.max() > 0:
        anyc += 1
    count = int((d > 8).sum())
    if count >= 20:
        big += 1
    if count > best[0]:
        best = (count, n)
print(f'{os.path.basename(out)}: {len(names)} frames, {anyc} with any change, {big} with >= 20 px changed by > 8 levels, '
      f'largest change {maxd} levels, mean change {np.mean(means):.3f} levels, most-changed frame {best[1]} ({best[0]} px > 8)')
if best[1]:
    n = best[1]
    a = np.asarray(Image.open(f'{a_dir}/{n}').convert('RGB')).astype(np.int16)
    b = np.asarray(Image.open(f'{b_dir}/{n}').convert('RGB')).astype(np.int16)
    d = np.abs(a - b)
    ys, xs = np.nonzero(d.max(2) > 8)
    y0, y1 = max(ys.min() - 32, 0), min(ys.max() + 33, a.shape[0])
    x0, x1 = max(xs.min() - 32, 0), min(xs.max() + 33, a.shape[1])
    tiles = [a[y0:y1, x0:x1], b[y0:y1, x0:x1], np.clip(d[y0:y1, x0:x1] * 8, 0, 255)]
    gap = np.full((y1 - y0, 8, 3), 40, np.int16)
    img = np.concatenate([tiles[0], gap, tiles[1], gap, tiles[2]], 1).astype(np.uint8)
    Image.fromarray(img).save(f'{out}-diff.png')
    print(f'  crop rows {y0}..{y1}, columns {x0}..{x1}: {out}-diff.png')
