# strip.py <S>: frame 79, mean luminance of the strip under each lamp beyond the core's reach (rows 208..240, the lamp's
# middle column +-3) and of the side field at the same rows (columns 12..30 away from the middle, both sides), both lamps.
import sys, numpy as np
S = sys.argv[1]; sys.path.insert(0, S + '/pt'); import geom, measure
lum = lambda p: measure.lum(measure.load(p))
cxs = [int(round(geom.project([x, -1.575, -7.925], 79)[0])) for x in (-2.5, 2.2)]
for r in (26, 51, 64):
    print(f'roughness {r/255:.2f}')
    for n, p in [('path trace', 'pt-f79-r{r}.raw'), ('main walk', 'new-f79/r{r}/walk.raw'), ('main still', 'new-f79/r{r}/still.raw'),
                 ('old walk', 'old-f79/r{r}/walk.raw'), ('old still', 'old-f79/r{r}/still.raw')]:
        L = lum(f'{S}/d/' + p.format(r=r))
        under = np.mean([L[208:241, c - 3:c + 4].mean() for c in cxs])
        side = np.mean([np.r_[L[208:241, c - 30:c - 11].ravel(), L[208:241, c + 12:c + 31].ravel()].mean() for c in cxs])
        print(f'   {n:12s} under {under:.5f}  side {side:.5f}  under/side {under/side:.2f}')
