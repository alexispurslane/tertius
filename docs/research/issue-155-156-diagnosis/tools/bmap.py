# bmap.py <run dir> [scenes]: the blind share of each traced pixel; prints the share of blind pixels (blind > 1/2) and
# writes <scene>-blind.png: the still darkened, blind share as red over it (full red at 1).
import sys, numpy as np
from PIL import Image
d = sys.argv[1]
for s in sys.argv[2:] or ["cabin", "seat", "cockpit", "deck"]:
    try:
        a = np.fromfile(f"{d}/{s}.bin", dtype=np.float32).reshape(-1, 4)
    except FileNotFoundError:
        continue
    w, h = int(a[0, 2]), int(a[0, 3])
    a = a[: w * h].reshape(h, w, 4)
    blind, traced = a[..., 0], a[..., 1] > 0.5
    print(f"{s} {w}x{h}: blind pixels (>1/2) {100*((blind>0.5)&traced).mean():.2f}%  any blind (>0.05) {100*((blind>0.05)&traced).mean():.2f}%")
    p = Image.open(f"{d}/{s}.png").convert('RGB')
    small = np.asarray(p.resize((w, h), Image.LANCZOS)).astype(float)
    k = np.clip(blind, 0, 1)[..., None] * traced[..., None]
    img = small * 0.5 * (1 - k) + np.array([255, 30, 30.0]) * k
    Image.fromarray(img.astype(np.uint8)).resize(p.size, Image.NEAREST).save(f"{d}/{s}-blind.png")
    np.save(f"{d}/{s}-blind.npy", np.where(traced, blind, -1))
