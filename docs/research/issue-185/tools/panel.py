# panel.py <out.png> <x0> <y0> <x1> <y1> <zoom> <gain> name=bin:channel ...: crops of the volume-only view side by side at a
# common scale (from the first), each with its floor hard edges (1/4 rule) and its pairs over 1/16 printed.
import sys, numpy as np
from PIL import Image
sys.path.insert(0, sys.argv[0].rsplit('/', 1)[0])
from volmap import hard_edges
out = sys.argv[1]; x0, y0, x1, y1, z = map(int, sys.argv[2:7]); gain = float(sys.argv[7])
tiles = []; scale = None
for spec in sys.argv[8:]:
    name, rest = spec.split('=', 1); path, ch = rest.rsplit(':', 1)
    a = np.fromfile(path, dtype=np.float32).reshape(-1, 4)
    w = int(a[:, 3].max()); a = a[: (a.shape[0] // w) * w].reshape(-1, w, 4)[:477]
    v = a[..., int(ch)]; code = np.round(a[..., 2])
    floor = code == 4
    nf, _ = hard_edges(v, floor); nf16, _ = hard_edges(v, floor, frac=1/16)
    v, floor = v[y0:y1, x0:x1], floor[y0:y1, x0:x1]
    nc, _ = hard_edges(v, floor); nc16, _ = hard_edges(v, floor, frac=1/16)
    print(f'{name}: floor hard edges {nf} (crop {nc}); pairs over 1/16 {nf16} (crop {nc16})')
    if scale is None: scale = gain / np.percentile(v[floor], 99)
    tiles.append(np.clip(v * scale, 0, 1) ** (1 / 2.2)); tiles.append(np.ones((v.shape[0], 3)))
img = np.kron(np.concatenate(tiles[:-1], axis=1), np.ones((z, z)))
Image.fromarray((img * 255).astype(np.uint8)).save(out)
