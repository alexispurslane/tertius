# floorcrop.py <out.png> <y0> <y1> <x0> <x1> <bin>...: crops of the floor's 4x-gain view, hard edges in red, stacked vertically.
import sys, numpy as np
from PIL import Image
sys.path.insert(0, sys.argv[0].rsplit('/', 1)[0])
from floor import load
from volmap import hard_edges
import os
GAIN = float(os.environ.get("GAIN", "1"))
out = sys.argv[1]; y0, y1, x0, x1 = map(int, sys.argv[2:6]); tiles = []; scale = None
for b in sys.argv[6:]:
    v, blind, code = load(b); floor = code == 4
    n, m = hard_edges(v, floor)
    if scale is None: scale = 1.0 / np.percentile(v[floor], 99)
    g = np.clip(v * scale * GAIN, 0, 1) ** (1 / 2.2)
    rgb = np.stack([g, g, g], -1); rgb[~floor] *= 0.3; rgb[m] = (1, 0, 0)
    tiles.append(rgb[y0:y1, x0:x1]); tiles.append(np.ones((4, x1 - x0, 3)))
img = np.concatenate(tiles, axis=0)
Image.fromarray((img * 255).astype(np.uint8)).resize(((x1 - x0) * int(os.environ.get("Z", "2")), img.shape[0] * int(os.environ.get("Z", "2"))), Image.NEAREST).save(out)
