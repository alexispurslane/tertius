# split.py <frames...>: the light of the shadowed ground in each dumped frame, split into the probes' diffuse light (view 1),
# the direct light (view 2) and the rest of the full image (the broad reflection), as luminance in scene units.
import sys, numpy as np
S = sys.argv[1]; W, H = 1280, 720; LUM = np.array([.2126, .7152, .0722])
def rd(view, name, f, c): return np.fromfile(f'{S}/dump/{view}/{name}-{f:03d}.bin', np.float32).reshape(H, W, c)
def octd(a):
    x, y = a[..., 0], a[..., 1]; n = np.stack([x, y, 1 - abs(x) - abs(y)], -1); t = np.maximum(-n[..., 2], 0)
    n[..., 0] += np.where(n[..., 0] >= 0, -t, t); n[..., 1] += np.where(n[..., 1] >= 0, -t, t)
    return n / np.linalg.norm(n, axis=-1, keepdims=True)
for f in map(int, sys.argv[2:]):
    full = rd('full', 'hdr', f, 4)[..., :3] @ LUM; v1 = rd('view1', 'hdr', f, 4)[..., :3] @ LUM; v2 = rd('view2', 'hdr', f, 4)[..., :3] @ LUM
    dd = rd('full', 'dd', f, 4)[..., :3] @ LUM; n = octd(rd('full', 'normal', f, 4)[..., :2].copy()); dist = rd('full', 'dist', f, 1)[..., 0]
    ground = (n[..., 1] > 0.95) & (dist > 0) & (dist < 40)
    lit = np.percentile(dd[ground], 95)
    shade = ground & (dd < 0.02 * lit)
    rest = full - v1 - v2
    print(f'{f:3d} shadowed {shade.sum():6d} full {full[shade].mean():.4f} probes {v1[shade].mean():.4f} direct {v2[shade].mean():.4f} rest {rest[shade].mean():.4f}  lit ground dd {lit:.3f}')
if len(sys.argv) > 1 and sys.argv[-1] == 'spec':
    pass
