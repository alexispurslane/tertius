# walksample.py <S> <prefix>: at walk frame 79, the ray sample, the slow history and the image, each averaged over
# phases 0 to 4, at the path trace's peak columns in the band (rows 186..199), as shares of the path trace.
import sys, numpy as np
S, pre = sys.argv[1], sys.argv[2]; sys.path.insert(0, S + '/pt'); import geom
def load(p): return np.nan_to_num(np.fromfile(p, np.float32).reshape(360, 640, 4), posinf=0, neginf=0)
lum = lambda a: a[..., :3] @ np.array([0.2126, 0.7152, 0.0722])
cols = [int(round(geom.project([x, -1.575, -7.925], 79)[0])) for x in (-2.5, 2.2)]
for r in (26, 51, 64):
    pt = lum(load(f'{S}/d/pt-f79-r{r}.raw'))
    peaks = [int(pt[186:200, cx - 30:cx + 31].mean(0).argmax()) + cx - 30 for cx in cols]
    at = lambda L: np.mean([L[186:200, p].mean() for p in peaks])
    out = {}
    for name in ('walksample', 'walkslow', 'walk'):
        out[name] = np.mean([at(lum(load(f'{S}/d/{pre}-p{k}/r{r}/{name}.raw'))) for k in range(5)]) / at(pt)
    print(f'roughness {r/255:.2f} {pre}: walk ray sample {out["walksample"]:.2f}, walk slow history {out["walkslow"]:.2f}, walk image {out["walk"]:.2f} of the path trace (means of phases 0..4)')
