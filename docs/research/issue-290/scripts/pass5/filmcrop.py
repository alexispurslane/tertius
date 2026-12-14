# filmcrop.py <a.png> <b.png> <y0> <y1> <x0> <x1> <out.png>: main | branch | |difference| x 8, full size, stacked vertically.
import sys, numpy as np
from PIL import Image
a = np.asarray(Image.open(sys.argv[1]).convert('RGB')).astype(np.int16)
b = np.asarray(Image.open(sys.argv[2]).convert('RGB')).astype(np.int16)
y0, y1, x0, x1 = map(int, sys.argv[3:7])
t = [a[y0:y1, x0:x1], b[y0:y1, x0:x1], np.clip(np.abs(a - b)[y0:y1, x0:x1] * 8, 0, 255)]
gap = np.full((6, x1 - x0, 3), 40, np.int16)
Image.fromarray(np.concatenate([t[0], gap, t[1], gap, t[2]], 0).astype(np.uint8)).save(sys.argv[7])
