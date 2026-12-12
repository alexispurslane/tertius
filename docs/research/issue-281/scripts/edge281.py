# edge281.py <dump root> <pt dir> <r255> <kind>...: #284's lamps-out edge error (scratchpad/284/en/edge4.py) on the HDR
# images, frames 48, 52 and 56. The edges are the steepest 10 % of the kind's own still image over the floor rows below
# the door's foot; the lamps' streak bands (columns within 30 of each lamp's reflection point) are left out. Each error
# is the mean |a - b| over those edges, over the path trace's floor mean outside the bands: walk = |walk - pt|,
# still = |still - pt| (still after 64 frames), rest = |walk - still|. Also the floor level outside the bands over the
# path trace's (still).
import sys, math, numpy as np
sys.path.insert(0, '/tmp/claude-1000/-home-alexis--t3-worktrees-tertius-t3-79bae27f-e9dde9ea07f5a464/5369ec58-fe9a-43ba-b4b7-9915865e9603/scratchpad/pt268'); import measure, geom
H, W = 360, 640
root, ptdir, r = sys.argv[1], sys.argv[2], sys.argv[3]
top = int(math.ceil(geom.project([0, -1.5, -8.0], 56)[1])) + 3
rows = np.zeros((H, W), bool); rows[top:, :] = True
def edges(s):
    a = np.pad(s, 1, mode='edge')
    across = a[:-2, 2:] + 2 * a[1:-1, 2:] + a[2:, 2:] - a[:-2, :-2] - 2 * a[1:-1, :-2] - a[2:, :-2]
    down = a[2:, :-2] + 2 * a[2:, 1:-1] + a[2:, 2:] - a[:-2, :-2] - 2 * a[:-2, 1:-1] - a[:-2, 2:]
    st = np.sqrt(across ** 2 + down ** 2); v = np.sort(st[rows]); least = v[min(len(v) - 1, int(0.9 * len(v)))]
    return rows & ((st > least) | ((least > 0) & (st == least)))
def bands(f):
    b = np.zeros((H, W), bool)
    for x in (-2.5, 2.2):
        cx = int(round(geom.project([x, -1.575, -7.925], f)[0])); b[:, max(0, cx - 30):cx + 31] = True
    return b & rows
for kind in sys.argv[4:]:
    acc = dict(walk=0.0, still=0.0, rest=0.0); n = 0; tm = 0.0; lvl = 0.0
    for f in (48, 52, 56):
        d = '%s/%s/f%d/r%s' % (root, kind, f, r)
        t = measure.lum(measure.load('%s/pt-f%d-r%s.raw' % (ptdir, f, r)))
        walk = measure.lum(measure.load(d + '/walk.raw')); still = measure.lum(measure.load(d + '/still.raw'))
        e = edges(still) & ~bands(f); m = rows & ~bands(f)
        acc['walk'] += np.abs(walk - t)[e].sum(); acc['still'] += np.abs(still - t)[e].sum(); acc['rest'] += np.abs(walk - still)[e].sum()
        n += e.sum(); tm += t[m].mean(); lvl += still[m].mean() / t[m].mean()
    print('r%s %-11s walk %.4f  still %.4f  rest %.4f  (%d edge px; still floor level / pt %.3f)' % (
        r, kind, acc['walk'] / n / (tm / 3), acc['still'] / n / (tm / 3), acc['rest'] / n / (tm / 3), n, lvl / 3))
