# an3.py <S>: the kinds of #252's block rays on the shadowed terminal floor (within 12 m), boarding frames 70 to 81, from
# the classification run (the age field holds the kind).
import sys, numpy as np
S = sys.argv[1]; W, H = 1280, 720; LUM = np.array([.2126, .7152, .0722]); F = list(range(70, 82))
def rd(d, name, f, c, w=W, h=H): return np.fromfile(f'{S}/h255/d/{d}/full/{name}-{f:03d}.bin', np.float32).reshape(h, w, c)
def octd(a):
    x, y = a[..., 0], a[..., 1]; n = np.stack([x, y, 1 - abs(x) - abs(y)], -1); t = np.maximum(-n[..., 2], 0)
    n[..., 0] += np.where(n[..., 0] >= 0, -t, t); n[..., 1] += np.where(n[..., 1] >= 0, -t, t)
    return n / np.linalg.norm(n, axis=-1, keepdims=True)
def mask(f):
    dd = rd('main', 'dd', f, 4)[..., :3] @ LUM; n = octd(rd('main', 'normal', f, 4)[..., :2].copy()); dist = rd('main', 'dist', f, 1)[..., 0]
    ground = (n[..., 1] > 0.95) & (dist > 0) & (dist < 40); shade = ground & (dd < 0.02 * np.percentile(dd[ground], 95))
    return shade & (dist < 12)
names = {1: 'unguided miss', 2: 'guided miss', 3: 'guided, does not count', 4: 'lit hit', 5: 'shown unguided hit', 6: 'shown guided hit'}
for src in ['block', 'own']:
    rows = {k: [] for k in names}
    for f in F:
        m = mask(f)
        if src == 'block':
            m = m[0::2, 0::2] & m[1::2, 0::2] & m[0::2, 1::2] & m[1::2, 1::2]; sz = (W // 2, H // 2)
        else: sz = (W, H)
        bl = rd('U3', f'{src}light', f, 4, *sz); w = rd('U3', f'{src}ray', f, 4, *sz)[..., 3].astype(np.uint32)
        kind = (w >> 1) & 0x3FFF; v = bl[..., :3] @ LUM; tr = m & ((w & 1) == 1)
        for k in names: rows[k].append(v[tr & (kind == k)])
    n = sum(np.concatenate(x).size for x in rows.values()); tot = sum(np.concatenate(x).sum() for x in rows.values())
    print(f'{src} rays: {n}')
    for k, x in rows.items():
        x = np.concatenate(x)
        print(f'  {names[k]:24s} rays {x.size / max(n, 1):5.3f}  mean {x.mean() if x.size else 0:8.3f}  cv {x.std() / x.mean() if x.size and x.mean() > 0 else 0:5.2f}  share of light {x.sum() / tot:5.3f}')
