import sys, numpy as np
from PIL import Image
c, m, out = sys.argv[1:4]
a = np.asarray(Image.open(c).convert("RGB"), dtype=np.float32); b = np.asarray(Image.open(m).convert("RGB"), dtype=np.float32)
d = np.abs(a - b).max(axis=2)
print("max", d.max(), "count>3", int((d > 3).sum()))
ys, xs = np.nonzero(d > 3); print("bbox x", xs.min() if len(xs) else None, xs.max() if len(xs) else None, "y", ys.min() if len(ys) else None, ys.max() if len(ys) else None)
img = (np.clip(d * 20, 0, 255)).astype(np.uint8)
base = (b * 0.5).astype(np.uint8); base[..., 0] = np.maximum(base[..., 0], img)
Image.fromarray(base).resize((960, 540)).save(out)
