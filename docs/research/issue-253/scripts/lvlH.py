# lvl.py <S> <tag> <alpha> <samples> <frames,..> <variants,..>: the shadowed ground's reflection (full - view1 - view2) of each
# variant's dumps d/<variant><tag>, on cells of 8 x 8 render pixels, against the GGX trace of pt (mode spec, ALPHA = alpha,
# F0 0.04) at 4 pixels per cell. The mask, the camera and the trace's scene come from the dumps of main (m06 holds the scene).
import sys, os, subprocess, numpy as np
S = sys.argv[1] + '/h253'; tag = sys.argv[2]; alpha = sys.argv[3]; NS = sys.argv[4]
frames = [int(x) for x in sys.argv[5].split(',')]; variants = sys.argv[6].split(',')
W, H = 1280, 720; LUM = np.array([.2126, .7152, .0722]); C = 8; h, w = H // C, W // C
def rd(d, view, name, f, c): return np.fromfile(f'{S}/d/{d}/{view}/{name}-{f:03d}.bin', np.float32).reshape(H, W, c)
def octd(a):
    x, y = a[..., 0], a[..., 1]; n = np.stack([x, y, 1 - abs(x) - abs(y)], -1); t = np.maximum(-n[..., 2], 0)
    n[..., 0] += np.where(n[..., 0] >= 0, -t, t); n[..., 1] += np.where(n[..., 1] >= 0, -t, t)
    return n / np.linalg.norm(n, axis=-1, keepdims=True)
def rays(f):
    cam = np.fromfile(f'{S}/d/m38/full/camera-{f:03d}.bin', np.float32).reshape(-1, 4)
    X, Y = np.meshgrid(np.arange(W) + .5, np.arange(H) + .5)
    M = np.linalg.inv(cam[5:9].astype(float)); q = np.stack([X / W * 2 - 1, Y / H * 2 - 1, np.full_like(X, .5), np.ones_like(X)], -1) @ M
    d = q[..., :3] / q[..., 3:]; d /= np.linalg.norm(d, axis=-1, keepdims=True)
    return np.where(((d @ cam[2, :3]) < 0)[..., None], -d, d)
def refl(d, f): return (rd(d, 'full', 'hdr', f, 4)[..., :3] - rd(d, 'view1', 'hdr', f, 4)[..., :3] - rd(d, 'view2', 'hdr', f, 4)[..., :3]) @ LUM
def dn(v): return v.replace('#', tag[1:]) if '#' in v else v + tag[1:]
for f in frames:
    dd = rd('m38', 'full', 'dd', f, 4)[..., :3] @ LUM; n = octd(rd('m38', 'full', 'normal', f, 4)[..., :2].copy()); dist = rd('m38', 'full', 'dist', f, 1)[..., 0]
    ground = (n[..., 1] > 0.95) & (dist > 0) & (dist < 40); shade = ground & (dd < 0.02 * np.percentile(dd[ground], 95))
    ray = rays(f); rng = np.random.default_rng(f); pts = []; cells = []; far = []
    for cy in range(h):
        for cx in range(w):
            m = shade[cy * C:(cy + 1) * C, cx * C:(cx + 1) * C]
            if m.sum() < 32: continue
            ys, xs = np.nonzero(m); ys, xs = ys + cy * C, xs + cx * C
            k = rng.choice(len(ys), 4, replace=False); t = dist[ys[k], xs[k]]; r = ray[ys[k], xs[k]]
            pts.append(np.concatenate([r * np.maximum(t - .05, 0)[:, None], r], -1)); cells.append((ys, xs)); far.append(np.median(dist[ys, xs]) > 12)
    out = f'{S}/pt/{tag}-{f}.bin'
    if not os.path.exists(out):
        np.concatenate(pts).astype(np.float64).tofile(f'{S}/pt/in-{tag}-{f}.bin')
        subprocess.run([f'{sys.argv[1]}/h247/pt8/pt', f'{S}/d/m38/full', f'{f:03d}', 'spec', f'{S}/pt/in-{tag}-{f}.bin', out, NS], check=True,
                       env={**os.environ, 'ALPHA': alpha, 'F0': '0.04'}, stderr=subprocess.DEVNULL)
    tr = (np.fromfile(out).reshape(-1, 6)[:, :3] @ LUM).reshape(-1, 4).mean(1); far = np.array(far)
    R = {v: refl(dn(v), f) for v in variants if os.path.exists(f'{S}/d/{dn(v)}/view2/hdr-{f:03d}.bin')}
    for name, sel in [('under the hull, beyond 12 m', far), ('terminal, within 12 m', ~far)]:
        if sel.sum() == 0: continue
        t = tr[sel]; line = f'{tag} {f:3d} {name}: cells {sel.sum():4d} trace {t.mean():.3f} (p10 {np.percentile(t, 10):.3f} p90 {np.percentile(t, 90):.3f})'
        for v, img in R.items():
            vals = np.array([img[ys, xs].mean() for (ys, xs), s in zip(cells, sel) if s])
            line += f'  {v} {vals.mean():.3f} ({vals.mean() / t.mean():.2f})'
        print(line, flush=True)
