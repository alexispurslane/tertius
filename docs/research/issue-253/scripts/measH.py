# measH.py <S> <frames a-b> <variants,..>: the shadowed ground's reflection R = full - view1 - view2 (luminance) of each variant's
# dumps d/<variant>, over consecutive frames: mean, step (mean |R(t+1) - R(t)|), grain (mean |R - its 5 x 5 box mean|) and
# mottle (mean |B(t+4) - B(t)| of B, the 15 x 15 box mean of R: the slow, wide part of the change), each also as a share
# of the mean. The masks come from the dumps of m38.
import sys, os, numpy as np
S = sys.argv[1] + '/h253'; a, b = map(int, sys.argv[2].split('-')); F = list(range(a, b + 1)); variants = sys.argv[3].split(',')
W, H = 1280, 720; LUM = np.array([.2126, .7152, .0722])
def rd(d, view, name, f, c): return np.fromfile(f'{S}/d/{d}/{view}/{name}-{f:03d}.bin', np.float32).reshape(H, W, c)
def octd(a):
    x, y = a[..., 0], a[..., 1]; n = np.stack([x, y, 1 - abs(x) - abs(y)], -1); t = np.maximum(-n[..., 2], 0)
    n[..., 0] += np.where(n[..., 0] >= 0, -t, t); n[..., 1] += np.where(n[..., 1] >= 0, -t, t)
    return n / np.linalg.norm(n, axis=-1, keepdims=True)
def box(a, k):
    r = k // 2; p = np.pad(a, r, mode='edge'); c = np.cumsum(np.cumsum(p, 0), 1); c = np.pad(c, ((1, 0), (1, 0)))
    return (c[k:, k:] - c[:-k, k:] - c[k:, :-k] + c[:-k, :-k]) / (k * k)
def regions(f):
    dd = rd('m38', 'full', 'dd', f, 4)[..., :3] @ LUM; n = octd(rd('m38', 'full', 'normal', f, 4)[..., :2].copy()); dist = rd('m38', 'full', 'dist', f, 1)[..., 0]
    ground = (n[..., 1] > 0.95) & (dist > 0) & (dist < 40); shade = ground & (dd < 0.02 * np.percentile(dd[ground], 95))
    return {'floor within 12 m': shade & (dist < 12), 'ground beyond 12 m': shade & (dist >= 12)}
def refl(v, f): return (rd(v, 'full', 'hdr', f, 4)[..., :3] - rd(v, 'view1', 'hdr', f, 4)[..., :3] - rd(v, 'view2', 'hdr', f, 4)[..., :3]) @ LUM
M = [regions(f) for f in F]
for v in variants:
    if not os.path.exists(f'{S}/d/{v}/view2/hdr-{b:03d}.bin'): continue
    R = [refl(v, f) for f in F]; B = [box(r, 15) for r in R]
    for name in M[0]:
        mean = np.mean([R[i][M[i][name]].mean() for i in range(len(F))])
        step = np.mean([np.abs(R[i + 1] - R[i])[M[i][name] & M[i + 1][name]].mean() for i in range(len(F) - 1)])
        grain = np.mean([np.abs(R[i] - box(R[i], 5))[M[i][name]].mean() for i in range(len(F))])
        mottle = np.mean([np.abs(B[i + 4] - B[i])[M[i][name] & M[i + 4][name]].mean() for i in range(len(F) - 4)])
        print(f'{a}-{b} {v:4s} {name:18s} mean {mean:6.3f}  step {step:6.3f} ({step / mean:5.3f})  grain {grain:6.3f} ({grain / mean:5.3f})  mottle {mottle:6.3f} ({mottle / mean:5.3f})', flush=True)
