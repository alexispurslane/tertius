# footplat.py <r255> <label>=<pose dir> ...: the candidate foot grain measure. Band: footcheck.py's columns, rows where the
# settled frame (still.raw) lies between 0.15 and 0.85 of its column's brightest floor light (the plateau). Grain: RMS over
# the band of the walk less its 5 x 5 mean, divided by the mean plateau over the band's columns. Beside it, the same with
# the band from the path trace and its plateau (the truth's reading of where and how bright the fade is).
import sys, math, numpy as np
sys.path.insert(0, '/tmp/claude-1000/-home-alexis--t3-worktrees-tertius-t3-79bae27f-e9dde9ea07f5a464/5369ec58-fe9a-43ba-b4b7-9915865e9603/scratchpad/pt268'); import measure, geom
E = '/tmp/claude-1000/-home-alexis--t3-worktrees-tertius-t3-79bae27f-e9dde9ea07f5a464/5369ec58-fe9a-43ba-b4b7-9915865e9603/scratchpad/284/en'
H, W = 360, 640; r = sys.argv[1]
def box5(a):
    p = np.pad(a, 2, mode='edge'); s = np.zeros_like(a)
    for dy in range(5):
        for dx in range(5): s += p[dy:dy + H, dx:dx + W]
    return s / 25
def col(x, f): return int(round(geom.project([x, -1.5, -8.0], f)[0]))
def band(t, f):
    top = int(math.ceil(geom.project([0, -1.5, -8.0], f)[1])) + 3
    b = np.zeros((H, W), bool); plat = []
    for x in range(col(-1.2, f) + 6, col(1.2, f) - 6 + 1):
        c = t[top:, x]; mx = c.max(); b[top:, x] = (c > 0.15 * mx) & (c < 0.85 * mx); plat.append(mx)
    return b, np.mean(plat)
for arg in sys.argv[2:]:
    lab, d = arg.split('=', 1); g = {}
    for f in (48, 52, 56):
        L = lambda n: measure.lum(measure.load('%s/f%d/r%s/%s' % (d, f, r, n)))
        pt = measure.lum(measure.load('%s/pt-f%d-r%s.raw' % (E, f, r)))
        w, s = L('walk.raw'), L('still.raw'); hp = w - box5(w)
        b, pl = band(s, f); bp, plp = band(pt, f)
        for k, v in (('own band', np.sqrt((hp[b] ** 2).mean()) / pl), ('pt band', np.sqrt((hp[bp] ** 2).mean()) / plp), ('plateau', pl), ('pt plateau', plp)):
            g.setdefault(k, []).append(v)
    print('r%s %-8s ' % (r, lab) + '  '.join('%s %.4f' % (k, np.mean(v)) for k, v in g.items()))
