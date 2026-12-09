# pair.py <out.png> <x0> <y0> <x1> <y1> <zoom> <bin:ch> <bin:ch>: two crops, 1x gain over 4x gain, common scale.
import sys, numpy as np
from PIL import Image
out = sys.argv[1]; x0, y0, x1, y1, z = map(int, sys.argv[2:7]); cols = []; scale = None
for spec in sys.argv[7:]:
    path, ch = spec.rsplit(':', 1)
    a = np.fromfile(path, dtype=np.float32).reshape(-1, 4); w = int(a[:, 3].max()); a = a[: (a.shape[0] // w) * w].reshape(-1, w, 4)[:477]
    v = a[y0:y1, x0:x1, int(ch)]; tr = a[y0:y1, x0:x1, 2] > 0.5
    if scale is None: scale = 1 / np.percentile(v[tr], 99.5)
    rows = [np.clip(v * scale * g, 0, 1) ** (1 / 2.2) for g in (1, 4)]
    cols += [np.concatenate([rows[0], np.ones((3, v.shape[1])), rows[1]]), np.ones((2 * v.shape[0] + 3, 3))]
img = np.kron(np.concatenate(cols[:-1], axis=1), np.ones((z, z)))
Image.fromarray((img * 255).astype(np.uint8)).save(out)
