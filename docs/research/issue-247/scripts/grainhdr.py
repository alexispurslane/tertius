# grainhdr.py <S>: the floor's reflection (full - view1 - view2) over 12 consecutive frames of the still deck camera, main against the fix:
# per region, the mean reflection, the mean |frame-to-frame change| and the per-pixel standard deviation over the frames, in scene units.
import sys, numpy as np
S = sys.argv[1]; W, H = 1280, 720; LUM = np.array([.2126, .7152, .0722]); F = range(100, 112)
def rd(root, v, name, f, c): return np.fromfile(f'{S}/{root}/{v}/{name}-{f:03d}.bin', np.float32).reshape(H, W, c)
def octd(a):
    x, y = a[..., 0], a[..., 1]; n = np.stack([x, y, 1 - abs(x) - abs(y)], -1); t = np.maximum(-n[..., 2], 0)
    n[..., 0] += np.where(n[..., 0] >= 0, -t, t); n[..., 1] += np.where(n[..., 1] >= 0, -t, t)
    return n / np.linalg.norm(n, axis=-1, keepdims=True)
n = octd(rd("gmain", "full", "normal", 100, 4)[..., :2].copy()); dist = rd("gmain", "full", "dist", 100, 1)[..., 0]
up = n[700, 640]; print("floor normal", up.round(3))
floor = ((n @ up) > 0.95) & (dist > 0)
regions = {'floor within 12 m': floor & (dist < 12), 'floor 12 to 40 m': floor & (dist >= 12) & (dist < 40), 'floor beyond 40 m': floor & (dist >= 40)}
for root in ['gmain', 'gU']:
    R = np.stack([(rd(root, 'full', 'hdr', f, 4)[..., :3] - rd(root, 'view1', 'hdr', f, 4)[..., :3] - rd(root, 'view2', 'hdr', f, 4)[..., :3]) @ LUM for f in F])
    for name, m in regions.items():
        r = R[:, m]; step = np.abs(np.diff(r, axis=0)).mean(); sd = r.std(axis=0).mean(); mean = r.mean()
        print(f'{root:6s} {name:18s} pixels {m.sum():6d} mean {mean:7.3f} step {step:6.3f} ({step / mean:5.3f} of mean) sd {sd:6.3f} ({sd / mean:5.3f})')
