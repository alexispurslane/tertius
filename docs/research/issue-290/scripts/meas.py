# meas.py <S> <frame>: lamp streak numbers of #290 for main c62b19407 (new), main 5aa68b372 (old) and the path trace.
import sys, numpy as np
S, f = sys.argv[1], int(sys.argv[2])
sys.path.insert(0, S + '/pt'); import geom, measure
H, W = 360, 640
def lum(path): return measure.lum(measure.load(path))
m = geom.floor_mask(f)
rows = (175, 240) if f == 100 else (174, 240)     # the halo window: the test's rows at frame 100, from the lamp foot at 79
def lamp(x):
    cx = int(round(geom.project([x, -1.575, -7.925], f)[0]))
    mb = geom.project([x, -1.65, -7.925], f)[1]           # row of the mirror image's bottom (the lamp's top, mirrored)
    return cx, mb
def numbers(L, ptL=None):
    out = []
    for x in (-2.5, 2.2):
        cx, mb = lamp(x)
        win = np.zeros_like(m); win[rows[0]:rows[1] + 1, cx - 30:cx + 31] = True; win &= m
        peak = L[win].max()
        halo = int((win & (L > 0.1 * peak)).sum())
        # the streak band: rows mirror bottom + 5 to + 18 (186 to 199 at frame 79), mean per column
        b0 = int(round(mb)) + 5; b1 = b0 + 13
        cols = np.arange(cx - 30, cx + 31); band = L[b0:b1 + 1, cx - 30:cx + 31].mean(0)
        i = int(band.argmax()); P = band[i]; xp = cols[i]
        # width: columns of the contiguous run around the band peak at or above half of it
        lo = i
        while lo > 0 and band[lo - 1] >= P / 2: lo -= 1
        hi = i
        while hi < len(band) - 1 and band[hi + 1] >= P / 2: hi += 1
        width = hi - lo + 1
        # height: rows from the mirror's bottom down whose mean over columns xp-1..xp+1 stays at or above half the band peak
        r0 = int(np.floor(mb)) + 1; prof = L[:, xp - 1:xp + 2].mean(1); y = r0
        while y < H and prof[y] >= P / 2: y += 1
        height = y - r0
        e = {}
        if ptL is not None:
            pwin = win & (ptL > 0.1 * ptL[win].max())
            below = np.zeros_like(m); below[int(round(mb)) + 1:, :] = True
            e = dict(inhalo=L[pwin].sum() / ptL[pwin].sum(), tail=L[win & ~pwin].sum() / ptL[win & ~pwin].sum(),
                     mirror=L[pwin & ~below].sum() / ptL[pwin & ~below].sum(), under=L[pwin & below].sum() / ptL[pwin & below].sum())
        out.append(dict(cx=cx, peak=peak, halo=halo, band=(b0, b1), P=P, xp=xp, width=width, height=height, **e))
    return out
pt = lum(f'{S}/d/pt-f{f}-r26.raw')
print(f'frame {f}, noise phase 0, halo window rows {rows[0]}..{rows[1]}, lamps at columns', [lamp(x)[0] for x in (-2.5, 2.2)])
print('%-6s %-14s %6s %8s %5s %10s %13s %8s %8s %7s %7s %7s %7s' % ('rough', 'image', 'edge', 'peak', 'halo', 'streak', 'w x h', 'h/w', 'band', 'inhalo', 'mirror', 'under', 'tail'))
for r in (26, 51, 64):
    ptL = lum(f'{S}/d/pt-f{f}-r{r}.raw')
    imgs = [('pt', ptL)]
    for v in ('new', 'old'):
        for k in ('walk', 'still'):
            imgs.append((f'{v} {k}', lum(f'{S}/d/{v}-f{f}/r{r}/{k}.raw')))
        imgs.append((f'{v} raymean', lum(f'{S}/d/{v}-f{f}/r{r}/raymean.raw')))
    for name, L in imgs:
        n = numbers(L, ptL); edge = measure.widths(L, f)['left']
        def avg(k): return np.mean([a[k] for a in n])
        print('%-6.2f %-14s %6.2f %8.2f %5d %10.4f %6.1f x %4.1f %8.2f %8s %7.3f %7.3f %7.3f %7.3f   per lamp: %s' % (
            r / 255, name, edge, avg('peak'), sum(a['halo'] for a in n), avg('P'), avg('width'), avg('height'),
            avg('height') / avg('width'), '%d-%d' % n[0]['band'], avg('inhalo'), avg('mirror'), avg('under'), avg('tail'),
            '; '.join(f"x{a['xp']} streak {a['P']:.4f} {a['width']}x{a['height']} halo {a['halo']} peak {a['peak']:.1f}" for a in n)))
