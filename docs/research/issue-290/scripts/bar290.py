# bar290.py <S>, PREFIXES=a,b: #290's bar at walk frame 79 over the noise phases of the dirs d/<prefix>-p<k>: the streak
# peak (meas.py: band rows 186..199, the brightest column within 30 of each lamp, both lamps averaged) over the path
# trace's, worst phase; the streak's w x h at half peak (meas.py); the lag glow: the mean light of the floor pixels in rows
# 174..185 from 8 to 18 columns inward of each lamp's middle (toward the doorway) over the path trace's; the side edge.
import sys, os, glob, numpy as np
S = sys.argv[1]; sys.argv = [S + '/meas.py', S, '79']
src = open(S + '/meas.py').read().split("pt = lum(f'{S}/d/pt-f{f}-r26.raw')")[0]; exec(src)
def glow(L):
    v = []
    for x, side in ((-2.5, 1), (2.2, -1)):
        cx = lamp(x)[0]; xs = list(range(cx + 8, cx + 19)) if side > 0 else list(range(cx - 18, cx - 7))
        win = np.zeros_like(m); win[174:186, xs] = True; win &= m; v.append(L[win].mean())
    return np.mean(v)
BAR = {26: 0.68, 51: 1.0, 64: 0.73}
for r in (26, 51, 64):
    ptL = lum(f'{S}/d/pt-f79-r{r}.raw'); pn = numbers(ptL); P = np.mean([a['P'] for a in pn]); G = glow(ptL)
    print(f'roughness {r/255:.2f}: path trace streak {P:.4f}, w x h {np.mean([a["width"] for a in pn]):.1f} x {np.mean([a["height"] for a in pn]):.1f}, glow {G:.5f}, edge {measure.widths(ptL, 79)["left"]:.2f}; bar {BAR[r]}')
    for pre in os.environ.get('PREFIXES', 'main').split(','):
        ks = sorted(int(d.rsplit('-p', 1)[1]) for d in glob.glob(f'{S}/d/{pre}-p[0-9]'))
        for kind in ('walk', 'still'):
            got = []
            for k in ks:
                L = lum(f'{S}/d/{pre}-p{k}/r{r}/{kind}.raw'); n = numbers(L)
                got.append((np.mean([a['P'] for a in n]) / P, np.mean([a['width'] for a in n]), np.mean([a['height'] for a in n]), glow(L) / G, measure.widths(L, 79)['left']))
            a = np.array(got)
            ok = 'pass' if a[:, 0].min() >= BAR[r] else 'FAIL'
            print(f'   {pre:8s} {kind:5s} p{ks}: streak/PT ' + ' '.join(f'{v:.2f}' for v in a[:, 0]) + f' worst {a[:, 0].min():.2f} ({ok})'
                  f'; w x h {a[:, 1].min():.1f}-{a[:, 1].max():.1f} x {a[:, 2].min():.1f}-{a[:, 2].max():.1f}; glow/PT mean {a[:, 3].mean():.1f} max {a[:, 3].max():.1f}; edge {a[:, 4].min():.2f}-{a[:, 4].max():.2f}')
