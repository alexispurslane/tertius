# stages3.py <S> <dump>...: as stages2.py, with the ray mean over the same still frames (64..255) as the history means.
import sys, numpy as np
S = sys.argv[1]; sys.path.insert(0, S + '/pt'); import geom
def load(p): return np.nan_to_num(np.fromfile(p, np.float32).reshape(360, 640, 4))
lum = lambda a: a[..., :3] @ np.array([0.2126, 0.7152, 0.0722])
cols = [int(round(geom.project([x, -1.575, -7.925], 79)[0])) for x in (-2.5, 2.2)]
for r in (26, 51, 64):
    pt = lum(load(f'{S}/d/pt-f79-r{r}.raw'))
    core = load(f'{S}/d/ptcore-f79-r{r}.raw') + load(f'{S}/d/ptcoreB-f79-r{r}.raw'); Lc = lum(core)
    peaks = [int(pt[186:200, cx - 30:cx + 31].mean(0).argmax()) + cx - 30 for cx in cols]
    at = lambda L: np.mean([L[186:200, p].mean() for p in peaks])
    P = at(pt); print(f'roughness {r/255:.2f}: PT {P:.4f}, L(core) / PT {at(Lc)/P:.3f}')
    for d in sys.argv[2:]:
        rm4, rm, sm, im = (at(lum(load(f'{S}/d/{d}/r{r}/{f}.raw'))) for f in ('raymean', 'raymean64', 'slowmean', 'hdrmean'))
        print(f'   {d:12s} ray mean 4..255 {rm4/P:.3f}, 64..255 {rm/P:.3f} of PT ({rm/at(Lc):.3f} of L(core)); slow mean {sm/rm:.3f} of ray mean 64..255; image mean {im/P:.3f} of PT')
