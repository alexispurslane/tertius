# Tool code: compares a still with main's. Prints the count of changed pixels (largest channel step > 0, > 2, > 8
# levels of 255) and the box of the 64x64 block with the most change; writes a crop sheet (main | variant | diff x8).
import sys
import numpy as np
from PIL import Image
a = np.asarray(Image.open(sys.argv[1]).convert("RGB")).astype(int)
b = np.asarray(Image.open(sys.argv[2]).convert("RGB")).astype(int)
d = np.abs(a - b).max(axis=2)
n0, n2, n8 = int((d > 0).sum()), int((d > 2).sum()), int((d > 8).sum())
h, w = d.shape
B = 64
blocks = d[: h // B * B, : w // B * B].reshape(h // B, B, w // B, B).sum(axis=(1, 3))
by, bx = np.unravel_index(np.argmax(blocks), blocks.shape)
cy, cx = by * B + B // 2, bx * B + B // 2
half = 120
y0, x0 = max(0, min(h - 2 * half, cy - half)), max(0, min(w - 2 * half, cx - half))
crop = lambda img: img[y0 : y0 + 2 * half, x0 : x0 + 2 * half]
diff = np.clip(d * 8, 0, 255)
sheet = np.concatenate([crop(a), crop(b), np.stack([crop(diff)] * 3, axis=2)], axis=1).astype(np.uint8)
if len(sys.argv) > 3:
    Image.fromarray(sheet).resize((sheet.shape[1] * 2, sheet.shape[0] * 2), Image.NEAREST).save(sys.argv[3])
print(f"changed {n0} (>2: {n2}, >8: {n8}) of {h*w}; max {int(d.max())}; crop x {x0}..{x0+2*half} y {y0}..{y0+2*half}")
