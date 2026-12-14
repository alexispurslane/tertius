# where.py <dumps> <variant> <r>: where the walk's extra light outside the still's streak region lies: the mean over seeds
# of (walk - still) outside the region (still >= 0.1 of its peak, dilated 2 px), summed by row band and by side.
import sys, numpy as np
from scipy.ndimage import binary_dilation
H, W = 360, 640
SEEDS = (0, 37, 101, 211, 503)
d, v, r = sys.argv[1], sys.argv[2], int(sys.argv[3])
def lum(p):
    a = np.nan_to_num(np.fromfile(p, dtype=np.float32).reshape(H, W, 4))
    return 0.2126 * a[..., 0] + 0.7152 * a[..., 1] + 0.0722 * a[..., 2]
acc = {}
inside = 0
for s in SEEDS:
    walk = lum(f'{d}/{v}-s{s}/r{r}/walk.raw'); still = lum(f'{d}/{v}-s{s}/r{r}/still.raw')
    for lamp in (196, 428):
        ws, ss = walk[174:250, lamp - 45:lamp + 45], still[174:250, lamp - 45:lamp + 45]
        m = binary_dilation(ss >= 0.1 * ss.max(), iterations=2)
        inside += ss[m].sum()
        diff = np.where(m, 0, ws - ss)
        rows = np.nonzero(m.any(1))[0]
        cols = np.nonzero(m.any(0))[0]
        parts = {'above region rows': diff[:rows.min()].sum(), 'beside, toward the doorway': 0, 'beside, away': 0, 'below region': diff[rows.max() + 1:].sum()}
        mid = diff[rows.min():rows.max() + 1]
        inward = 1 if lamp < 320 else -1
        c0 = (cols.min() + cols.max()) / 2
        xs = np.arange(90) - c0
        parts['beside, toward the doorway'] = mid[:, xs * inward > 0].sum()
        parts['beside, away'] = mid[:, xs * inward <= 0].sum()
        for k, x in parts.items():
            acc[k] = acc.get(k, 0) + x
print(v, r, ' '.join(f'{k}: {x / inside:+.4f}' for k, x in acc.items()))
