import sys, numpy as np
from PIL import Image
S = sys.argv[1]
z = np.load(f"{S}/mt-branch/dump-exit/pane-228.npz"); m = z["mask"]; h, w = m.shape
x0, y0, x1, y1 = z["box"]
lum = np.array([.2126, .7152, .0722])
def img(f): return np.fromfile(f"{f}/hdr.f32", np.float32).reshape(h, w, 4)[..., :3].astype(float)
M = img(f"{S}/mt-main/dump-exit/renderer-0/frame-1")[:, ::-1]
f0 = 0.16 * float(z["refl"]) ** 2
F = f0 + (1 - f0) * (1 - np.clip(z["cos"], 0, 1)) ** 5
R = F[..., None] * M
a = img(f"{S}/mt-main/dump-exit/renderer-0/frame-0"); b = img(f"{S}/mt-branch/dump-exit/renderer-0/frame-0")
scale = 1 / (R[m] @ lum).mean() * 0.25
tiles = []
for t in (a, b, R):
    t = np.where(m[..., None], t, 0)[y0:y1, x0:x1] * scale
    t = np.clip(t / (1 + t), 0, 1) ** (1 / 2.2)
    tiles.append((t * 255).astype(np.uint8))
Image.fromarray(np.concatenate(tiles, 1)).resize(((x1 - x0) * 3 * 2, (y1 - y0) * 2)).save(f"{S}/exit-table-crops.png")
