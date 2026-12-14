# hits.py: the engine's direct diffuse light (the dump's dd, which the probes' hits share: ARayThatHitsALitWallCarries...)
# against the trace's light of the first surface (pt rad: albedo times direct E/pi, plus glow) at the same eye pixels.
# Env: S (holds pt8), TOOLS (#208's tools).
import sys, os, numpy as np
sys.path.insert(0, os.environ['TOOLS'])
from common import Dump, trace, points, LUM
d = Dump('orbitcabin')
H, W = d.dist.shape
ys, xs = np.meshgrid(np.arange(4, H, 8), np.arange(4, W, 8), indexing='ij'); ys, xs = ys.ravel(), xs.ravel()
ok = d.dist[ys, xs] > 0
ys, xs = ys[ok], xs[ok]
ns = int(sys.argv[1]) if len(sys.argv) > 1 else 256
o = trace('orbitcabin', 'rad', points(d, ys, xs), 'hits', ns).reshape(-1, 5)
img = trace('orbitcabin', 'img', points(d, ys, xs), 'hitsimg', 16).reshape(-1, 6)
eng = d.dd[ys, xs] @ LUM
alb = d.base[ys, xs] @ LUM
n = d.n[ys, xs]
dist = d.dist[ys, xs]
tdir = img[:, 3:6] @ LUM         # trace's direct E/pi at the hit
trad = o[:, 0]                   # trace's albedo * direct E/pi + glow
np.savez(os.environ['S'] + '/hits.npz', ys=ys, xs=xs, eng=eng, alb=alb, n=n, dist=dist, tdir=tdir, trad=trad, hit=o[:, 1])
def row(name, m):
    if m.sum() == 0:
        print(name, 'none'); return
    e, t = eng[m].sum(), trad[m].sum()
    print(f'{name}\tpixels {m.sum()}\tengine dd {eng[m].mean():.4f}\ttrace {trad[m].mean():.4f}\tratio {e/t:.4f}'
          f'\tengine dd/base {(eng[m]/np.maximum(alb[m],1e-4)).mean():.4f}\ttrace direct E/pi {tdir[m].mean():.4f}')
lit = trad > 0.05 * trad.max()
up = n[:, 1] > 0.9
far = dist > 1e4
row('all', np.ones_like(lit))
row('floor (normal up)', up & ~far)
row('floor, sunlit', up & ~far & lit)
row('far (earth)', far)
row('far, sunlit', far & lit)
row('near, sunlit, not floor', ~up & ~far & lit)
# Pixel by pixel on the sunlit floor: the ratio's spread.
m = up & ~far & lit
if m.sum():
    r = eng[m] / np.maximum(trad[m], 1e-9)
    print('sunlit floor ratio per pixel: median %.4f p10 %.4f p90 %.4f' % (np.median(r), np.percentile(r, 10), np.percentile(r, 90)))
