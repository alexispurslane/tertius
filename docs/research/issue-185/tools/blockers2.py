# blockers2.py <bin> <x> <y0> <y1>: rows of the sample list of diag-k2; per corner of level 2 (and 1): share and blocker.
import sys, numpy as np
a = np.fromfile(sys.argv[1], dtype=np.float32).reshape(-1, 4)
HEAD, LH, CR = 4, 3, 4; LR = LH + 8 * CR; SR = HEAD + 3 * LR
pts = [(x, y) for x, ys in ((480, range(419, 447)), (400, range(436, 466)), (330, range(331, 336))) for y in ys]
X, y0, y1 = map(int, sys.argv[2:5])
for i, (x, y) in enumerate(pts):
    if x != X or not (y0 <= y <= y1): continue
    r = a[i * SR:(i + 1) * SR]
    d = r[2]; luma = 0.2126 * d[0] + 0.7152 * d[1] + 0.0722 * d[2]
    line = f'{x},{y} luma {luma:.4f} |'
    for L in range(3):
        b = r[HEAD + L * LR:]
        if b[1, :2].sum() < 1e-3: continue
        for c in range(8):
            cr = b[LH + CR * c: LH + CR * (c + 1)]
            w, fr, own, hd = cr[0]; blk, t, cov, lv = cr[2]; box, rr = cr[3, :2]
            if w < 0.02 or fr < 0.5 or blk < 0.005: continue
            line += f' L{L}c{c} w{w:.2f} s{own:.2f} t{t:.2f} cov{cov:.2f} r{rr:.1f} box{box:+.2f} h{(lv-int(lv))*1000-500:.0f}cm |'
    print(line)
