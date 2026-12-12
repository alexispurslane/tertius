# grainboard.py <S>: grain of the shadowed ground's reflection (full - view1 - view2) over 12 consecutive frames of the boarding (70 to 81),
# main (gmain) against the fix (gU). The shadowed ground is split_lib.py's rule on main's dump of each frame. Per region:
#   step  - mean |change from one frame to the next| at the pixels in the region in both frames (the camera's motion adds to both trees),
#   grain - mean |value - its 5 x 5 box mean| within each frame (the motion does not add to it),
# each also as a share of the region's mean reflection.
import sys, numpy as np
S = sys.argv[1]; W, H = 1280, 720; LUM = np.array([.2126, .7152, .0722]); F = list(range(70, 82))
def rd(root, v, name, f, c): return np.fromfile(f'{S}/{root}/{v}/{name}-{f:03d}.bin', np.float32).reshape(H, W, c)
def octd(a):
    x, y = a[..., 0], a[..., 1]; n = np.stack([x, y, 1 - abs(x) - abs(y)], -1); t = np.maximum(-n[..., 2], 0)
    n[..., 0] += np.where(n[..., 0] >= 0, -t, t); n[..., 1] += np.where(n[..., 1] >= 0, -t, t)
    return n / np.linalg.norm(n, axis=-1, keepdims=True)
def regions(f):
    dd = rd('gmain', 'full', 'dd', f, 4)[..., :3] @ LUM; n = octd(rd('gmain', 'full', 'normal', f, 4)[..., :2].copy()); dist = rd('gmain', 'full', 'dist', f, 1)[..., 0]
    ground = (n[..., 1] > 0.95) & (dist > 0) & (dist < 40); shade = ground & (dd < 0.02 * np.percentile(dd[ground], 95))
    return {'within 12 m': shade & (dist < 12), 'beyond 12 m': shade & (dist >= 12)}
def box5(a):
    p = np.pad(a, 2, mode='edge'); c = np.cumsum(np.cumsum(p, 0), 1); c = np.pad(c, ((1, 0), (1, 0)))
    return (c[5:, 5:] - c[:-5, 5:] - c[5:, :-5] + c[:-5, :-5]) / 25
masks = [regions(f) for f in F]
for root in ['gmain', 'gU']:
    R = [(rd(root, 'full', 'hdr', f, 4)[..., :3] - rd(root, 'view1', 'hdr', f, 4)[..., :3] - rd(root, 'view2', 'hdr', f, 4)[..., :3]) @ LUM for f in F]
    for name in ['within 12 m', 'beyond 12 m']:
        steps = [np.abs(R[i + 1] - R[i])[masks[i][name] & masks[i + 1][name]].mean() for i in range(len(F) - 1)]
        grains = [np.abs(R[i] - box5(R[i]))[masks[i][name]].mean() for i in range(len(F))]
        mean = np.mean([R[i][masks[i][name]].mean() for i in range(len(F))])
        print(f'{root:6s} {name:12s} mean {mean:6.3f}  step {np.mean(steps):6.3f} ({np.mean(steps) / mean:5.3f})  grain {np.mean(grains):6.3f} ({np.mean(grains) / mean:5.3f})')
