# split.py <S> [variant dirs...]: frame 79. Splits each lamp's floor window (rows 182..260, columns +-30 around the lamp,
# below the mirror image) by the least angle between the floor normal and a half vector that reflects the eye to any point
# of the lamp's box: 'core' pixels (<= 7.2 deg, the rays' core can reach the lamp) and 'beyond' pixels (7.2 to 20 deg,
# only the probes' read can bring the lamp). Prints each image's light in each part over the path trace's, both lamps summed.
import sys, numpy as np
S = sys.argv[1]; sys.path.insert(0, S + '/pt'); import geom, measure
f = 79; o = geom.eye(f); d = geom.rays(f); m = geom.floor_mask(f)
g = np.linspace(0, 1, 9)
def least_map(x):
    lo, hi = np.array([x - 0.075, -1.5, -8.075]), np.array([x + 0.075, -1.35, -7.925])
    P = np.array([lo + (hi - lo) * np.array([a, b, c]) for a in g for b in g for c in g])
    cx = int(round(geom.project([x, -1.575, -7.925], f)[0]))
    A = np.full((360, 640), np.inf)
    for y in range(182, 261):
        for xx in range(cx - 30, cx + 31):
            if not m[y, xx]: continue
            dd = d[y, xx]; t = (geom.FLOOR - o[1]) / dd[1]; p = o + t * dd
            L = P - p; L /= np.linalg.norm(L, axis=1, keepdims=True); h = -dd + L; h /= np.linalg.norm(h, axis=1, keepdims=True)
            A[y, xx] = np.degrees(np.arccos(min(h[:, 1].max(), 1.0)))
    return A
A = np.minimum(least_map(-2.5), least_map(2.2))
core = A <= 7.2; beyond = (A > 7.2) & (A <= 20)
print(f'frame 79: core pixels {core.sum()}, beyond pixels {beyond.sum()} (both lamps)')
lum = lambda p: measure.lum(measure.load(p))
names = [('walk', 'new-f79/r{r}/walk.raw'), ('still', 'new-f79/r{r}/still.raw'), ('ray mean', 'new-f79/r{r}/raymean.raw'),
         ('old walk', 'old-f79/r{r}/walk.raw'), ('old still', 'old-f79/r{r}/still.raw'), ('old ray mean', 'old-f79/r{r}/raymean.raw')]
for v in sys.argv[2:]:
    names += [(f'{v} walk', v + '/r{r}/walk.raw'), (f'{v} still', v + '/r{r}/still.raw')]
for r in (26, 51, 64):
    pt = lum(f'{S}/d/pt-f79-r{r}.raw')
    print(f'roughness {r/255:.2f}: path trace light in core part {pt[core].sum():.2f}, beyond {pt[beyond].sum():.2f}')
    for n, p in names:
        L = lum(f'{S}/d/' + p.format(r=r))
        print(f'   {n:28s} core {L[core].sum() / pt[core].sum():6.3f}   beyond {L[beyond].sum() / pt[beyond].sum():6.3f}')
