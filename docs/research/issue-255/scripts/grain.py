# grain.py <S> <variant>...: the shadowed ground's reflection (full - view1 - view2) over boarding frames 70 to 81: its mean,
# frame-to-frame step and 5 x 5 grain, absolute and as a share of the mean, with the history length on the terminal floor.
import sys, numpy as np
S = sys.argv[1]; W, H = 1280, 720; LUM = np.array([.2126, .7152, .0722]); F = list(range(70, 82))
def base(v, view): return f'{S}/h247/gmain/{view}' if v == 'main' and view != 'full' else (f'{S}/h255/d/main/full' if v == 'main' else f'{S}/h255/d/{v}/{view}')
def rd(v, name, f, c, view='full'): return np.fromfile(f'{base(v, view)}/{name}-{f:03d}.bin', np.float32).reshape(H, W, c)
def octd(a):
    x, y = a[..., 0], a[..., 1]; n = np.stack([x, y, 1 - abs(x) - abs(y)], -1); t = np.maximum(-n[..., 2], 0)
    n[..., 0] += np.where(n[..., 0] >= 0, -t, t); n[..., 1] += np.where(n[..., 1] >= 0, -t, t)
    return n / np.linalg.norm(n, axis=-1, keepdims=True)
def regions(f):
    dd = rd('main', 'dd', f, 4)[..., :3] @ LUM; n = octd(rd('main', 'normal', f, 4)[..., :2].copy()); dist = rd('main', 'dist', f, 1)[..., 0]
    ground = (n[..., 1] > 0.95) & (dist > 0) & (dist < 40); shade = ground & (dd < 0.02 * np.percentile(dd[ground], 95))
    return {'within 12 m': shade & (dist < 12), 'beyond 12 m': shade & (dist >= 12)}
def box5(a):
    p = np.pad(a, 2, mode='edge'); c = np.cumsum(np.cumsum(p, 0), 1); c = np.pad(c, ((1, 0), (1, 0)))
    return (c[5:, 5:] - c[:-5, 5:] - c[5:, :-5] + c[:-5, :-5]) / 25
M = [regions(f) for f in F]
for v in sys.argv[2:]:
    R = [(rd(v, 'hdr', f, 4)[..., :3] - rd(v, 'hdr', f, 4, 'view1')[..., :3] - rd(v, 'hdr', f, 4, 'view2')[..., :3]) @ LUM for f in F]
    L = np.concatenate([rd(v, 'slow', f, 4)[..., 3][M[i]['within 12 m']] for i, f in enumerate(F)])
    for name in ['within 12 m', 'beyond 12 m']:
        steps = [np.abs(R[i + 1] - R[i])[M[i][name] & M[i + 1][name]].mean() for i in range(len(F) - 1)]
        grains = [np.abs(R[i] - box5(R[i]))[M[i][name]].mean() for i in range(len(F))]
        mean = np.mean([R[i][M[i][name]].mean() for i in range(len(F))])
        extra = f'  history {L.mean():5.1f}' if name == 'within 12 m' else ''
        print(f'{v:6s} {name:12s} mean {mean:6.3f}  step {np.mean(steps):6.3f} ({np.mean(steps) / mean:5.3f})  grain {np.mean(grains):6.3f} ({np.mean(grains) / mean:5.3f}){extra}')
