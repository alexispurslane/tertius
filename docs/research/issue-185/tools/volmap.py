# volmap.py <bin> <out.png> [scale] [crop x0 y0 x1 y1]: the volume-only view of a volmap probe, its hard-edge count.
# A hard edge is a pair of neighbor traced pixels whose volume light differs by more than 1/4 of the larger value.
import sys, numpy as np
from PIL import Image
def load(path):
    a = np.fromfile(path, dtype=np.float32).reshape(-1, 4)
    w = int(a[:, 3].max())
    traced = a[:, 2] > 0.5
    rows = a.shape[0] // w
    a = a[: rows * w].reshape(rows, w, 4)
    tr = a[..., 2] > 0.5
    h = np.nonzero(tr.any(axis=1))[0].max() + 1
    return a[:h, :, 1], tr[:h], a[:h, :, 0]
def hard_edges(v, traced, frac=0.25, floor=1e-5):
    n = 0; mask = np.zeros(v.shape, bool)
    for ax in (0, 1):
        a = v[:-1] if ax == 0 else v[:, :-1]; b = v[1:] if ax == 0 else v[:, 1:]
        ta = traced[:-1] if ax == 0 else traced[:, :-1]; tb = traced[1:] if ax == 0 else traced[:, 1:]
        e = (np.abs(a - b) > frac * np.maximum(a, b)) & ta & tb & (np.maximum(a, b) > floor)
        n += int(e.sum())
        if ax == 0: mask[:-1] |= e
        else: mask[:, :-1] |= e
    return n, mask
if __name__ == '__main__':
    v, tr, blind = load(sys.argv[1])
    scale = float(sys.argv[3]) if len(sys.argv) > 3 else 1.0 / np.percentile(v[tr], 99)
    if len(sys.argv) > 7:
        x0, y0, x1, y1 = map(int, sys.argv[4:8]); v, tr = v[y0:y1, x0:x1], tr[y0:y1, x0:x1]
    n, mask = hard_edges(v, tr)
    img = np.clip(v * scale, 0, 1) ** (1 / 2.2)
    Image.fromarray((img * 255).astype(np.uint8)).save(sys.argv[2])
    print(f"size {v.shape[1]}x{v.shape[0]} hard edges {n} scale {scale:.4g}")
