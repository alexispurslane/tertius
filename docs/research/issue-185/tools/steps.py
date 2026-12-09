# steps.py <out.png> <frac> <x0> <y0> <x1> <y1> <zoom> <bin>: the floor's view at 1x gain beside the same with each neighbor
# pair that differs by more than frac of the larger value in red.
import sys, numpy as np
from PIL import Image
sys.path.insert(0, sys.argv[0].rsplit('/', 1)[0])
from volmap import hard_edges
from floor import load
out = sys.argv[1]; frac = float(sys.argv[2]); x0, y0, x1, y1, z = map(int, sys.argv[3:8])
v, blind, code = load(sys.argv[8])
v, code = v[y0:y1, x0:x1], code[y0:y1, x0:x1]
floor = code == 4
n, m = hard_edges(v, floor, frac=frac)
print('pairs over', frac, n)
scale = 1.0 / np.percentile(v[floor], 99)
g = np.clip(v * scale, 0, 1) ** (1 / 2.2)
a = np.stack([g, g, g], -1); b = a.copy(); b[m] = (1, 0, 0)
img = np.concatenate([a, np.ones((a.shape[0], 3, 3)), b], axis=1)
img = np.kron(img, np.ones((z, z, 1)))
Image.fromarray((img * 255).astype(np.uint8)).save(out)
