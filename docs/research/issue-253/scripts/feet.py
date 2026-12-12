import sys, numpy as np
from PIL import Image
S = sys.argv[1] + '/h253'; f = int(sys.argv[2]); W, H = 1280, 720; LUM = np.array([.2126, .7152, .0722])
def rd(d, view, name, c): return np.fromfile(f'{S}/d/{d}/{view}/{name}-{f:03d}.bin', np.float32).reshape(H, W, c)
rows = []
for v in sys.argv[3].split(','):
    full = rd(v, 'full', 'hdr', 4)[..., :3] @ LUM; v1 = rd(v, 'view1', 'hdr', 4)[..., :3] @ LUM; v2 = rd(v, 'view2', 'hdr', 4)[..., :3] @ LUM
    tiles = []
    for img in (full, v1, full - v1 - v2):
        c = img[560:720, 470:790]; s = np.percentile(c, 98) + 1e-6
        tiles.append(np.clip(c / s, 0, 1) ** (1 / 2.2))
    rows.append(np.concatenate(tiles, 1))
Image.fromarray((np.concatenate(rows, 0) * 255).astype(np.uint8)).resize((960 * 2, 160 * 2 * len(rows))).save(sys.argv[4])
