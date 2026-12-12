S = sys.argv[1]; W, H = 1280, 720; LUM = np.array([.2126, .7152, .0722]); F = list(range(70, 82))
def rd(root, name, f, c, w=W, h=H, v='full'): return np.fromfile(f'{S}/h247/{root}/{v}/{name}-{f:03d}.bin', np.float32).reshape(h, w, c)
def octd(a):
    x, y = a[..., 0], a[..., 1]; n = np.stack([x, y, 1 - abs(x) - abs(y)], -1); t = np.maximum(-n[..., 2], 0)
    n[..., 0] += np.where(n[..., 0] >= 0, -t, t); n[..., 1] += np.where(n[..., 1] >= 0, -t, t)
    return n / np.linalg.norm(n, axis=-1, keepdims=True)
def mask(f):
    dd = rd('gmain', 'dd', f, 4)[..., :3] @ LUM; n = octd(rd('gmain', 'normal', f, 4)[..., :2].copy()); dist = rd('gmain', 'dist', f, 1)[..., 0]
    ground = (n[..., 1] > 0.95) & (dist > 0) & (dist < 40); shade = ground & (dd < 0.02 * np.percentile(dd[ground], 95))
    return shade & (dist < 12)
def blockmask(f):
    m = mask(f); return m[0::2, 0::2] & m[1::2, 0::2] & m[0::2, 1::2] & m[1::2, 1::2]
