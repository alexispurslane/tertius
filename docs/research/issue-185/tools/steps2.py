# steps2.py <out.png> <frac> <x0> <y0> <x1> <y1> <zoom> <bin:channel>...: each view with its floor steps over frac in red.
import sys, numpy as np
from PIL import Image
sys.path.insert(0, sys.argv[0].rsplit('/', 1)[0])
from volmap import hard_edges
out = sys.argv[1]; frac = float(sys.argv[2]); x0, y0, x1, y1, z = map(int, sys.argv[3:8]); tiles = []; scale = None
for spec in sys.argv[8:]:
    path, ch = spec.rsplit(':', 1)
    a = np.fromfile(path, dtype=np.float32).reshape(-1, 4); w = int(a[:, 3].max()); a = a[: (a.shape[0] // w) * w].reshape(-1, w, 4)[:477]
    v = a[y0:y1, x0:x1, int(ch)]; floor = np.round(a[y0:y1, x0:x1, 2]) == 4
    n, m = hard_edges(v, floor, frac=frac); print(spec, n)
    if scale is None: scale = 3 / np.percentile(v[floor], 99)
    g = np.clip(v * scale, 0, 1) ** (1 / 2.2); rgb = np.stack([g, g, g], -1); rgb[m] = (1, 0, 0)
    tiles += [rgb, np.ones((v.shape[0], 3, 3))]
img = np.kron(np.concatenate(tiles[:-1], axis=1), np.ones((z, z, 1)))
Image.fromarray((img * 255).astype(np.uint8)).save(out)
