# an1.py <S>: #255 diagnosis on boarding frames 70 to 81, the shadowed terminal floor within 12 m.
import sys, numpy as np
S = sys.argv[1]; W, H = 1280, 720; LUM = np.array([.2126, .7152, .0722]); F = list(range(70, 82))
D = {'main': f'{S}/h255/d/main', 'U': f'{S}/h255/d/U'}
def rd(tree, name, f, c, w=W, h=H, v='full'):
    base = D[tree] if not (tree == 'main' and v != 'full') else f'{S}/h247/gmain'
    return np.fromfile(f'{base}/{v}/{name}-{f:03d}.bin', np.float32).reshape(h, w, c)
def octd(a):
    x, y = a[..., 0], a[..., 1]; n = np.stack([x, y, 1 - abs(x) - abs(y)], -1); t = np.maximum(-n[..., 2], 0)
    n[..., 0] += np.where(n[..., 0] >= 0, -t, t); n[..., 1] += np.where(n[..., 1] >= 0, -t, t)
    return n / np.linalg.norm(n, axis=-1, keepdims=True)
def mask(f):
    dd = rd('main', 'dd', f, 4)[..., :3] @ LUM; n = octd(rd('main', 'normal', f, 4)[..., :2].copy()); dist = rd('main', 'dist', f, 1)[..., 0]
    ground = (n[..., 1] > 0.95) & (dist > 0) & (dist < 40); shade = ground & (dd < 0.02 * np.percentile(dd[ground], 95))
    return shade & (dist < 12)
def box(a, r=2):
    k = 2 * r + 1; p = np.pad(a, r); c = np.cumsum(np.cumsum(p, 0), 1); c = np.pad(c, ((1, 0), (1, 0)))
    return c[k:, k:] - c[:-k, k:] - c[k:, :-k] + c[:-k, :-k]
M = [mask(f) for f in F]
print('A. history length (slow history alpha) on the floor')
for t in ['main', 'U']:
    L = np.concatenate([rd(t, 'slow', f, 4)[..., 3][M[i]] for i, f in enumerate(F)])
    print(f'  {t:5s} mean {L.mean():6.2f}  p10 {np.percentile(L, 10):5.1f}  median {np.median(L):5.1f}  p90 {np.percentile(L, 90):5.1f}  share at most 8: {np.mean(L <= 8):4.2f}')
print('C. reflection grain (full - view1 - view2)')
for t in ['main', 'U']:
    g = []; m = []
    for i, f in enumerate(F):
        R = (rd(t, 'hdr', f, 4)[..., :3] - rd(t, 'hdr', f, 4, v='view1')[..., :3] - rd(t, 'hdr', f, 4, v='view2')[..., :3]) @ LUM
        g.append(np.abs(R - box(R) / 25)[M[i]].mean()); m.append(R[M[i]].mean())
    print(f'  {t:5s} mean {np.mean(m):6.3f} grain {np.mean(g):6.3f} ({np.mean(g) / np.mean(m):5.3f})')
print('   the resolved sample (before the history), its grain')
for t in ['main', 'U']:
    g = []; m = []
    for i, f in enumerate(F):
        R = rd(t, 'sample', f, 4)[..., :3] @ LUM
        g.append(np.abs(R - box(R) / 25)[M[i]].mean()); m.append(R[M[i]].mean())
    print(f'  {t:5s} mean {np.mean(m):7.3f} grain {np.mean(g):7.3f} ({np.mean(g) / np.mean(m):5.3f})')
print('B. block rays by kind (#252)')
for t in ['main', 'U']:
    kinds = {}
    tot = 0
    for i, f in enumerate(F):
        m = M[i]; bm = m[0::2, 0::2] & m[1::2, 0::2] & m[0::2, 1::2] & m[1::2, 1::2]
        bl = rd(t, 'blocklight', f, 4, W // 2, H // 2); w = rd(t, 'blockray', f, 4, W // 2, H // 2)[..., 3].astype(np.uint32)
        tr = bm & ((w & 1) == 1); v = bl[..., :3] @ LUM; d = bl[..., 3]
        lit = (w & 0x10000) != 0
        groups = {'no light, distance 0': tr & (d == 0), 'lit hit': tr & lit & (d > 0), 'shown hit': tr & ~lit & (d > 0)}
        for k, g in groups.items():
            kinds.setdefault(k, []).append(v[g])
        tot += v[tr].sum()
    n = sum(np.concatenate(x).size for x in kinds.values())
    for k, x in kinds.items():
        x = np.concatenate(x)
        if x.size: print(f'  {t:5s} {k:22s} rays {x.size / n:4.2f} mean {x.mean():8.3f} cv {x.std() / max(x.mean(), 1e-9):5.2f} share of light {x.sum() / tot:4.2f} p99 {np.percentile(x, 99):8.2f}')
