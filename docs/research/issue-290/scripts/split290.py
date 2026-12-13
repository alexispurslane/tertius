# split290.py <S>: at the path trace's peak columns in the band (rows 186..199) of walk frame 79: the walk sample, still
# frames 0 to 7 and the still ray mean (frames 64..255), each phase-averaged, over the path trace; then the split by ray
# source from the diagnostic trees d1 (Σ ω ℓ / Σ ω by source), d2 (share of Σ ω by source), d3 (core used, rays).
import sys, numpy as np
S = sys.argv[1]; sys.path.insert(0, S + '/pt'); import geom
def load(p): return np.nan_to_num(np.fromfile(p, np.float32).reshape(360, 640, 4), posinf=0, neginf=0)
lum = lambda a: a[..., :3] @ np.array([0.2126, 0.7152, 0.0722])
cols = [int(round(geom.project([x, -1.575, -7.925], 79)[0])) for x in (-2.5, 2.2)]
for r in (26, 51, 64):
    pt = lum(load(f'{S}/d/pt-f79-r{r}.raw'))
    peaks = [int(pt[186:200, cx - 30:cx + 31].mean(0).argmax()) + cx - 30 for cx in cols]
    at = lambda L: np.mean([L[186:200, p].mean() for p in peaks])
    P = at(pt)
    ph = lambda tree, name, f=lum: np.mean([at(f(load(f'{S}/d/{tree}-p{k}/r{r}/{name}.raw'))) for k in range(5)])
    print(f'roughness {r/255:.2f}: PT {P:.4f}')
    print('   sample / PT: walk f79 %.2f | still 0..7: %s | still mean 64..255 %.2f' % (ph('d0', 'walksample') / P,
          ' '.join('%.2f' % (ph('d0', f'stillsample-{i}') / P) for i in range(8)), ph('d0', 'raymean64') / P))
    ch = lambda c: (lambda a: a[..., c])
    for name, lab in (('walksample', 'walk f79'), ('raymean64', 'still mean')):
        light = [ph('d1', name, ch(c)) / P for c in range(3)]
        share = [ph('d2', name, ch(c)) for c in range(3)]
        core, n, alln = [ph('d3', name, ch(c)) for c in range(3)]
        print(f'   {lab:10s} light/PT by source own {light[0]:.3f} near4 {light[1]:.3f} footprint {light[2]:.3f} (sum {sum(light):.3f});'
              f' share of Σω own {share[0]:.2f} near4 {share[1]:.2f} footprint {share[2]:.2f}; core used {core:.2f}, rays in set {n:.1f} of {alln:.1f}')
