# specks.py <label>=<frame dir> ...: on the walked HDR frames 40..119 at roughness 0.2 (f%03d.raw), two measures.
# Specks: floor pixels outside the door's reflection (the door's reflected columns widened by 12 px are left out) whose
# luminance lies above twice the 9 x 9 median and at least 0.02 above it, that are the brightest of their 5 x 5 window,
# and above twice the 21 x 21 median (so not the rim of the lamp's own bright reflection): the round flecks on the dark
# floor around the lamps. Reported as specks per frame, inside the lamps' boxes (70 x 90 px under each lamp) and elsewhere.
# Foot grain: per frame, the root mean square of luminance minus its 5 x 5 box mean over the lower half of the door's
# reflected columns (inset by 6 px), over that band's mean; mean over the frames.
import sys, numpy as np
from scipy.ndimage import median_filter, uniform_filter, maximum_filter
sys.path.insert(0, '/tmp/claude-1000/-home-alexis--t3-worktrees-tertius-t3-79bae27f-e9dde9ea07f5a464/5369ec58-fe9a-43ba-b4b7-9915865e9603/scratchpad/pt268'); import geom
H, W = 360, 640
def lum(a): return 0.2126 * a[..., 0] + 0.7152 * a[..., 1] + 0.0722 * a[..., 2]
for arg in sys.argv[1:]:
    lab, d = arg.split('=', 1); lamp = other = 0; grain = []
    for f in range(40, 120):
        L = lum(np.nan_to_num(np.fromfile('%s/f%03d.raw' % (d, f), dtype=np.float32).reshape(H, W, 4))[..., :3])
        top = int(np.ceil(geom.project([0, -1.5, -8.0], f)[1])) + 3
        l = int(round(geom.project([-1.2, -1.5, -8.0], f)[0])); r = int(round(geom.project([1.2, -1.5, -8.0], f)[0]))
        med = median_filter(L, size=9)
        sp = (L > 2 * med) & (L > med + 0.02) & (L >= maximum_filter(L, size=5)) & (median_filter(L, size=21) < 0.5 * L); sp[:top] = False; sp[:, l - 12:r + 13] = False
        box = np.zeros((H, W), bool)
        for x in (-2.5, 2.2):
            c = int(round(geom.project([x, -1.5, -8.0], f)[0])); box[top:top + 90, max(c - 35, 0):c + 35] = True
        lamp += (sp & box).sum(); other += (sp & ~box).sum()
        b = np.zeros((H, W), bool); b[(top + H) // 2:, l + 6:r - 5] = True
        g = L - uniform_filter(L, 5); grain.append(np.sqrt((g[b] ** 2).mean()) / L[b].mean())
    print('%-26s specks per frame: lamps %6.1f  elsewhere %6.1f   foot grain %.4f' % (lab, lamp / 80, other / 80, np.mean(grain)))
