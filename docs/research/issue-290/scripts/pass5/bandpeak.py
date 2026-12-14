# bandpeak.py <dumps> <variant>...: #314's band peak (rows top..top+13, columns lamp +- 30, brightest column mean) in the
# walk's lit frame 79 and the settled still's lit frame, and in the slow history images, for band tops 177..179.
import sys, numpy as np
H, W = 360, 640
SEEDS = (0, 37, 101, 211, 503)
d, variants = sys.argv[1], sys.argv[2:]
def lum(p):
    a = np.nan_to_num(np.fromfile(p, dtype=np.float32).reshape(H, W, 4))
    return 0.2126 * a[..., 0] + 0.7152 * a[..., 1] + 0.0722 * a[..., 2]
def lampcols(still):
    cols = []
    for lamp in (194, 428):
        w = still[166:173, lamp - 45:lamp + 45]
        on = np.nonzero((w >= 39).any(0))[0]
        cols.append(lamp - 45 + int(round((on[0] + on[-1]) / 2)))
    return cols
def bandpeak(a, cols, top):
    return np.mean([a[top:top + 14, c - 30:c + 31].mean(0).max() for c in cols])
for r in (51, 64):
    pt = {51: 0.7904, 64: 1.2705}[r]
    for top in range(183, 192):
        for v in variants:
            row = []
            for s in SEEDS:
                p = f'{d}/{v}-s{s}/r{r}'
                still = lum(f'{p}/still.raw'); walk = lum(f'{p}/walk.raw')
                cols = lampcols(still)
                row.append((bandpeak(walk, cols, top), bandpeak(still, cols, top),
                            bandpeak(lum(f'{p}/walkslow.raw'), cols, top), bandpeak(lum(f'{p}/stillslow.raw'), cols, top)))
            a = np.array(row)
            print(f'r{r} top {top} {v:5s} walk/PT {a[:,0].mean()/pt:.3f} still/PT {a[:,1].mean()/pt:.3f} walk/still lit {np.mean(a[:,0]/a[:,1]):.3f} '
                  f'slow walk/still {np.mean(a[:,2]/a[:,3]):.3f}  seeds walk/PT ' + ' '.join(f'{x/pt:.3f}' for x in a[:,0]) + f' cols {cols}')
