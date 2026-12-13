# walkmean.py <S> <variant>...: the streak band peak (rows mirror bottom + 5 to + 18, per walk frame's own pose) averaged
# over walk frames 60..79, and at frame 79 alone, per roughness; plus the still and the ray mean at frame 79.
import sys, numpy as np
S = sys.argv[1]; sys.path.insert(0, S + '/pt'); import geom, measure
def band_peak(L, f):
    out = []
    for x in (-2.5, 2.2):
        cx = int(round(geom.project([x, -1.575, -7.925], f)[0])); mb = geom.project([x, -1.65, -7.925], f)[1]
        b0 = int(round(mb)) + 5
        out.append(L[b0:b0 + 14, cx - 30:cx + 31].mean(0).max())
    return np.mean(out)
lum = lambda p: measure.lum(measure.load(p))
for r in (26, 51, 64):
    pt = band_peak(lum(f'{S}/d/pt-f79-r{r}.raw'), 79)
    print(f'roughness {r/255:.2f}: path trace band peak at frame 79 {pt:.4f}')
    for v in sys.argv[2:]:
        w = [band_peak(lum(f'{S}/d/{v}/r{r}/f{f:03d}.raw'), f) for f in range(60, 80)]
        st = band_peak(lum(f'{S}/d/{v}/r{r}/still.raw'), 79); rm = band_peak(lum(f'{S}/d/{v}/r{r}/raymean.raw'), 79)
        print(f'   {v:16s} walk 60..79 mean {np.mean(w):.4f} ({np.mean(w)/pt:.2f} of pt), frame 79 {w[-1]:.4f}, still {st:.4f} ({st/pt:.2f}), ray mean {rm:.4f} ({rm/pt:.2f})')
