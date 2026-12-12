# tailsplit2.py: the resolved ray samples of the r20 walk, frames 40..119, on the base tree (whole lobe, c = 1). The
# sample image is sparse (most pixels hold no sample in a frame), so only pixels with a sample count. s0 = every ray's
# light, s1 = only rays with the half vector inside the 7.2° cap, s2 = only the tail's rays (same draws; s1 + s2 = s0).
# A bright sample: luminance above A (absolute: above the door's radiance, 2.9, which is the brightest light that the core
# sees on this floor besides the lamps), or above K times the mean of the samples in its 15 x 15 window (relative).
# Origin: the tail when s2 holds more than half of the sample's light.
import sys, numpy as np
from scipy.ndimage import uniform_filter
sys.path.insert(0, '/tmp/claude-1000/-home-alexis--t3-worktrees-tertius-t3-79bae27f-e9dde9ea07f5a464/5369ec58-fe9a-43ba-b4b7-9915865e9603/scratchpad/pt268'); import geom
O = sys.argv[1]; H, W = 360, 640
def lum(a): return 0.2126 * a[..., 0] + 0.7152 * a[..., 1] + 0.0722 * a[..., 2]
def load(s, f): return lum(np.nan_to_num(np.fromfile('%s/tail/s%d/r51/s%03d.raw' % (O, s, f), dtype=np.float32).reshape(H, W, 4))[..., :3])
names = ('lamps', 'door foot', 'rest of floor')
acc = {}
maxes = {0: [], 1: [], 2: []}
for f in range(40, 120):
    a = [load(s, f) for s in (0, 1, 2)]
    for s in (0, 1, 2): maxes[s].append(a[s].max())
    top = int(np.ceil(geom.project([0, -1.5, -8.0], f)[1])) + 3
    l = int(round(geom.project([-1.2, -1.5, -8.0], f)[0])); r = int(round(geom.project([1.2, -1.5, -8.0], f)[0]))
    has = a[0] > 0; has[:top] = False
    n = uniform_filter(has.astype(float), 15); m = uniform_filter(np.where(has, a[0], 0), 15)
    local = m / np.maximum(n, 1e-6)
    reg = np.full((H, W), 2, np.int8)
    door = np.zeros((H, W), bool); door[(top + H) // 2:, l - 6:r + 7] = True; reg[door] = 1
    for x in (-2.5, 2.2):
        c = int(round(geom.project([x, -1.5, -8.0], f)[0])); reg[top:top + 90, max(c - 35, 0):c + 35] = 0
    tail = a[2] > 0.5 * a[0]
    for crit, fly in (('above 2.9', has & (a[0] > 2.9)), ('above 4x local mean', has & (a[0] > 4 * local)), ('above 8x local mean', has & (a[0] > 8 * local))):
        for g in range(3):
            k = (crit, g); m_ = fly & (reg == g); s_ = has & (reg == g)
            v = acc.get(k, [0, 0, 0, 0.0, 0.0])
            v[0] += m_.sum(); v[1] += (m_ & tail).sum(); v[2] += s_.sum(); v[3] += a[0][m_].sum(); v[4] += a[2][m_].sum(); acc[k] = v
    if f == 100:
        img = np.zeros((H, W, 3), np.uint8)
        g8 = (np.clip(lum(np.nan_to_num(np.fromfile('%s/tail/s0/r51/f100.raw' % O, dtype=np.float32).reshape(H, W, 4))[..., :3]) * 0.5331, 0, None))
        g8 = ((g8 / (1 + g8)) ** (1 / 2.2) * 150).astype(np.uint8)
        for k in range(3): img[..., k] = g8
        fly = has & (a[0] > 4 * local)
        img[fly & tail] = (255, 50, 30); img[fly & ~tail] = (40, 170, 255)
        with open(O + '/media/tailsplit-f100.ppm', 'wb') as fh:
            fh.write(b'P6 %d %d 255\n' % (W, H)); fh.write(img.tobytes())
for (crit, g), (n, t, s, L0, L2) in sorted(acc.items()):
    print('%-20s %-13s bright samples %6d of %7d (%.2f %%), from the tail %6d (%5.1f %%), tail share of their light %5.1f %%' % (crit, names[g], n, s, 100.0 * n / max(s, 1), t, 100.0 * t / max(n, 1), 100.0 * L2 / max(L0, 1e-9)))
print('max sample luminance per frame, median over frames 40..119: all %.2f, core only %.2f, tail only %.2f' % tuple(np.median(maxes[s]) for s in (0, 1, 2)))
print('frames where the core-only max exceeds 2.9: %d of 80' % sum(1 for v in maxes[1] if v > 2.9))
