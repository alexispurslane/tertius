# raw2.py <S>: the traced block reflection rays' light on the shadowed terminal floor (within 12 m), boarding frames 70 to 81.
import sys, numpy as np
exec(open(f'{sys.argv[1]}/h255/common.py').read())
for root in ['gmain', 'gU']:
    L = []; D = []
    for f in F:
        bm = blockmask(f)
        bl = rd(root, 'blocklight', f, 4, W // 2, H // 2); br = rd(root, 'blockray', f, 4, W // 2, H // 2)
        tr = bm & ((br[..., 3].astype(np.uint32) & 1) == 1)
        L.append((bl[..., :3] @ LUM)[tr]); D.append(bl[..., 3][tr])
    v = np.concatenate(L); d = np.concatenate(D)
    s = np.sort(v)[::-1]; tot = s.sum(); n = s.size
    print(f'{root:6s} traced {n:7d} mean {v.mean():7.3f} median {np.median(v):7.3f} cv {v.std() / v.mean():5.2f} zero {np.mean(v == 0):4.2f} '
          f'top1% {s[:n // 100].sum() / tot:4.2f} top5% {s[:n // 20].sum() / tot:4.2f} p99/mean {np.percentile(v, 99) / v.mean():5.1f} max/mean {s[0] / v.mean():6.1f}')
    for lo, hi in [(0, 0.001), (0.001, 5), (5, 15), (15, 40), (40, 1e9)]:
        k = (d >= lo) & (d < hi)
        if k.sum(): print(f'    distance {lo:6g} to {hi:6g} m: rays {k.mean():4.2f}  mean {v[k].mean():8.3f}  share of light {v[k].sum() / tot:4.2f}  cv {v[k].std() / max(v[k].mean(), 1e-9):5.2f}')
