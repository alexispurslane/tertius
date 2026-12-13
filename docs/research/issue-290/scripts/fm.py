import sys, numpy as np
S = sys.argv[1]; sys.path.insert(0, S + '/pt'); import geom
def load(p): return np.nan_to_num(np.fromfile(p, np.float32).reshape(360, 640, 4))
lum = lambda a: a[..., :3] @ np.array([0.2126, 0.7152, 0.0722])
cols = [int(round(geom.project([x, -1.575, -7.925], 79)[0])) for x in (-2.5, 2.2)]
for r in (26, 51, 64):
    pt = lum(load(f'{S}/d/pt-f79-r{r}.raw'))
    peaks = [int(pt[186:200, cx - 30:cx + 31].mean(0).argmax()) + cx - 30 for cx in cols]
    at = lambda L: np.mean([L[186:200, p].mean() for p in peaks])
    print(f'roughness {r/255:.2f}')
    for d in sys.argv[2:]:
        D = f'{S}/d/{d}/r{r}'; R = lum(load(D + '/raymean64.raw')); F = lum(load(D + '/fastmean.raw')); sl = load(D + '/slowmean.raw')
        print(f'   {d:14s} fast/ray {at(F)/at(R):.3f}  slow/ray {at(lum(sl))/at(R):.3f}  slow length {at(sl[..., 3]):.1f}; floor mid fast/ray {F[250:300,280:360].mean()/R[250:300,280:360].mean():.3f}')
