# smear.py <dumps dir> <variant>...: the light that the walk (frame 79) puts outside the still's streak region, against
# the still's own light there, per lamp window, as a share of the still streak's light. Mean over the five seeds.
import sys, numpy as np
from scipy.ndimage import binary_dilation
H, W = 360, 640
SEEDS = (0, 37, 101, 211, 503)
LAMPS = (194, 428)
ROWS = (174, 250)  # the floor below the lamps (the emitters fill rows 166 to 173)
HALF = 45
d, variants = sys.argv[1], sys.argv[2:]
def lum(p):
    a = np.nan_to_num(np.fromfile(p, dtype=np.float32).reshape(H, W, 4))
    return 0.2126 * a[..., 0] + 0.7152 * a[..., 1] + 0.0722 * a[..., 2]
def window(a, lamp): return a[ROWS[0]:ROWS[1], lamp - HALF:lamp + HALF]
def mask_of(still, share):
    m = still >= share * still.max()
    return binary_dilation(m, iterations=2)
for r in (51, 64):
    for share in (0.1, 0.05):
        print(f'roughness {r / 255:.2f}, streak region: still >= {share} of its peak, dilated 2 px')
        print('  variant      mask     signed smear   positive smear   walk out / still out   per seed signed')
        for v in variants:
            for maskfrom in ('own', variants[0]):
                signed, positive, ratio, per = [], [], [], []
                for s in SEEDS:
                    walk = lum(f'{d}/{v}-s{s}/r{r}/walk.raw')
                    still = lum(f'{d}/{v}-s{s}/r{r}/still.raw')
                    ref = still if maskfrom == 'own' else lum(f'{d}/{variants[0]}-s{s}/r{r}/still.raw')
                    sg = po = wo = so = inside = 0.0
                    for lamp in LAMPS:
                        w, st, m = window(walk, lamp), window(still, lamp), mask_of(window(ref, lamp), share)
                        out = ~m
                        sg += (w - st)[out].sum()
                        po += np.maximum(w - st, 0)[out].sum()
                        wo += w[out].sum()
                        so += st[out].sum()
                        inside += st[m].sum()
                    signed.append(sg / inside); positive.append(po / inside); ratio.append(wo / so); per.append(sg / inside)
                print(f'  {v:12s} {maskfrom:8s} {np.mean(signed):+.4f}        {np.mean(positive):.4f}           {np.mean(ratio):.3f}                 ' + ' '.join(f'{x:+.3f}' for x in per))
