# blockers.py <bin> x y0 y1: per row, the level-2 corners with weight, own share, and the plane that blocks the most:
# its block, t along the line (0 at the start, 1 at the field point), its mask's cover, grid level and height over the place.
import sys, numpy as np
a = np.fromfile(sys.argv[1], dtype=np.float32).reshape(-1, 4)
HEAD, LH, CR = 4, 3, 3; LR = LH + 8 * CR; SR = HEAD + 3 * LR
pts = [(x, y) for x in (330, 400, 480, 540) for y in range(320, 477)]
X, y0, y1 = map(int, sys.argv[2:5])
for i, (x, y) in enumerate(pts):
    if x != X or not (y0 <= y <= y1): continue
    r = a[i * SR:(i + 1) * SR]
    d = r[2]; luma = 0.2126 * d[0] + 0.7152 * d[1] + 0.0722 * d[2]
    print(f'{x},{y} luma {luma:.4f} place {r[0,:3]}')
    for L in range(3):
        b = r[HEAD + L * LR:]
        if b[1, :2].sum() < 1e-3: continue
        for c in range(8):
            cr = b[LH + CR * c: LH + CR * (c + 1)]
            w, fr, own, hd = cr[0]; lum = cr[1, 0]; fp = cr[1, 1:4]
            blk, t, cov, lv = cr[2]
            if w < 0.02 or fr < 0.5: continue
            lvl = int(lv); h = (lv - lvl) * 1000 - 500
            bt = f' block {blk:.2f} at t {t:.2f} cover {cov:.2f} by L{lvl} plane, {h:.0f} cm over the place' if blk > 0.005 else ''
            print(f'   L{L} c{c} w{w:.2f} share {own:.2f} lum {lum:.4f} point {fp}{bt}')
