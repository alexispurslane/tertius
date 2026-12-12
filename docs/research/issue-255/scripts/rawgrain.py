# rawgrain.py <S>: the block rays' own grain on the shadowed terminal floor: |ray light - the mean of the traced rays in its
# 5 x 5 blocks|, over frames 70 to 81, with and without the rays that brought no light (distance 0).
import sys, numpy as np
exec(open(f'{sys.argv[1]}/h255/common.py').read())
def box(a):
    p = np.pad(a, 2); c = np.cumsum(np.cumsum(p, 0), 1); c = np.pad(c, ((1, 0), (1, 0)))
    return c[5:, 5:] - c[:-5, 5:] - c[5:, :-5] + c[:-5, :-5]
for root in ['gmain', 'gU']:
    g = []; m = []; z = []; hitfrac = []
    for f in F:
        bm = blockmask(f)
        bl = rd(root, 'blocklight', f, 4, W // 2, H // 2); br = rd(root, 'blockray', f, 4, W // 2, H // 2)
        tr = (br[..., 3].astype(np.uint32) & 1) == 1
        v = np.where(tr, bl[..., :3] @ LUM, 0.0)
        mean5 = box(v) / np.maximum(box(tr.astype(float)), 1)
        k = bm & tr
        g.append(np.abs(v - mean5)[k].mean()); m.append(v[k].mean())
        hitfrac.append((bl[..., 3][k] > 0).mean())
    print(f'{root:6s} ray mean {np.mean(m):7.3f}  ray grain {np.mean(g):7.3f} ({np.mean(g) / np.mean(m):5.3f})  rays with a hit {np.mean(hitfrac):4.2f}')
