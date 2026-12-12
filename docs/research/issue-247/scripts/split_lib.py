S = sys.argv[1]; W, H = 1280, 720; LUM = np.array([.2126, .7152, .0722])
def rd(view, name, f, c): return np.fromfile(f'{S}/dump/{view}/{name}-{f:03d}.bin', np.float32).reshape(H, W, c)
def octd(a):
    x, y = a[..., 0], a[..., 1]; n = np.stack([x, y, 1 - abs(x) - abs(y)], -1); t = np.maximum(-n[..., 2], 0)
    n[..., 0] += np.where(n[..., 0] >= 0, -t, t); n[..., 1] += np.where(n[..., 1] >= 0, -t, t)
    return n / np.linalg.norm(n, axis=-1, keepdims=True)
def shaded(f):
    dd = rd('full', 'dd', f, 4)[..., :3] @ LUM; n = octd(rd('full', 'normal', f, 4)[..., :2].copy()); dist = rd('full', 'dist', f, 1)[..., 0]
    ground = (n[..., 1] > 0.95) & (dist > 0) & (dist < 40)
    lit = np.percentile(dd[ground], 95)
    return ground & (dd < 0.02 * lit), dict(dd=dd, n=n, dist=dist)
