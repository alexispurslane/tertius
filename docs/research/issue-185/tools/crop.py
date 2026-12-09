# crop.py <out.png> <x0> <y0> <x1> <y1> <zoom> <bin>...: the volume-only view's crop of each probe, at 1x (top) and 4x gain (bottom),
# one column per probe, with a common scale from the first probe; prints each crop's hard edges.
import sys, numpy as np
from PIL import Image
sys.path.insert(0, sys.argv[0].rsplit('/', 1)[0])
from volmap import load, hard_edges
out = sys.argv[1]; x0, y0, x1, y1, z = map(int, sys.argv[2:7]); bins = sys.argv[7:]
cols = []; scale = None
for b in bins:
    v, tr, _ = load(b); v, tr = v[y0:y1, x0:x1], tr[y0:y1, x0:x1]
    if scale is None: scale = 1.0 / np.percentile(v[tr], 99.5)
    n, _ = hard_edges(v, tr)
    print(b, 'hard edges', n)
    rows = [np.clip(v * scale * g, 0, 1) ** (1 / 2.2) for g in (1, 4)]
    cols.append(np.concatenate([rows[0], np.ones((4, v.shape[1])), rows[1]], axis=0))
    cols.append(np.ones((cols[-1].shape[0], 4)))
img = np.concatenate(cols[:-1], axis=1)
img = np.kron(img, np.ones((z, z)))
Image.fromarray((img * 255).astype(np.uint8)).save(out)
