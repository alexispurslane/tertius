# stages2.py <S> <dump>...: the band (rows 186..199) at the path trace's peak column of each lamp, mean of both lamps:
# PT, the core-only path trace L(core) and its weight share c_pt, then per dump dir the ray mean, the slow history's
# time mean and the image's time mean (still frames 64..255), all over PT and the slow and image means over the ray mean.
import sys, numpy as np
S = sys.argv[1]; sys.path.insert(0, S + '/pt'); import geom
def load(p): return np.nan_to_num(np.fromfile(p, np.float32).reshape(360, 640, 4))
lum = lambda a: a[..., :3] @ np.array([0.2126, 0.7152, 0.0722])
cols = [int(round(geom.project([x, -1.575, -7.925], 79)[0])) for x in (-2.5, 2.2)]
for r in (26, 51, 64):
    pt = lum(load(f'{S}/d/pt-f79-r{r}.raw'))
    core = load(f'{S}/d/ptcore-f79-r{r}.raw') + load(f'{S}/d/ptcoreB-f79-r{r}.raw')
    Lc, share = lum(core), core[..., 3]
    peaks = [int(pt[186:200, cx - 30:cx + 31].mean(0).argmax()) + cx - 30 for cx in cols]
    at = lambda L: np.mean([L[186:200, p].mean() for p in peaks])
    P = at(pt)
    print(f'roughness {r/255:.2f}: PT {P:.4f}, L(core) {at(Lc):.4f} ({at(Lc)/P:.3f} of PT), c_pt {at(share):.3f}, c_pt L(core) / PT {at(share*Lc)/P:.3f}')
    for d in sys.argv[2:]:
        rm, sm, im = (at(lum(load(f'{S}/d/{d}/r{r}/{f}.raw'))) for f in ('raymean', 'slowmean', 'hdrmean'))
        print(f'   {d:12s} ray mean {rm/P:.3f} of PT ({rm/at(Lc):.3f} of L(core)), slow mean {sm/P:.3f} ({sm/rm:.3f} of ray mean), image mean {im/P:.3f} ({im/sm:.3f} of slow mean)')
