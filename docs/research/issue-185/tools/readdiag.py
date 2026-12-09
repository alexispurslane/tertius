# readdiag.py <bin> [x] [y0 y1]: per sample: luma, and per level: share, seenOwn, seenBlind, weights, and the corners.
import sys, numpy as np
a = np.fromfile(sys.argv[1], dtype=np.float32).reshape(-1, 4)
HEAD, LH, CR = 4, 3, 2; LR = LH + 8 * CR; SR = HEAD + 3 * LR
pts = [(x, y) for x in (330, 400, 480, 540) for y in range(320, 477)]
X = int(sys.argv[2]) if len(sys.argv) > 2 else None
y0, y1 = (int(sys.argv[3]), int(sys.argv[4])) if len(sys.argv) > 4 else (0, 9999)
verbose = '-v' in sys.argv
prev = None
for i, (x, y) in enumerate(pts):
    if X is not None and x != X or not (y0 <= y <= y1): continue
    r = a[i * SR:(i + 1) * SR]
    if r[0, 3] < 0: print(x, y, 'not traced'); continue
    d = r[2]; luma = 0.2126 * d[0] + 0.7152 * d[1] + 0.0722 * d[2]
    jump = '' if prev is None else f'{(luma - prev) / max(luma, prev) * 100:+5.1f}%'
    prev = luma
    line = f'{x},{y} L{luma:.4f} {jump:7s} blind{r[1,3]:.2f} |'
    for L in range(3):
        b = r[HEAD + L * LR:]
        sh, so, sb, rd = b[0]; wo, wb, rem, bl = b[1]
        line += f' {L}: sh{sh:.2f} so{so:.2f} sb{sb:.2f} w{wo:.2f}/{wb:.2f} |'
    print(line)
    if verbose:
        for L in range(3):
            b = r[HEAD + L * LR:]
            f = b[2, :3]; base = int(b[2, 3])
            cs = ' '.join(f'c{c}:w{b[LH+2*c,0]:.2f}{"F" if b[LH+2*c,1]>0.5 else "b"} o{b[LH+2*c,2]:.2f} h{b[LH+2*c,3]:.2f} lum{b[LH+2*c+1,0]:.3f}' for c in range(8))
            print(f'    L{L} f({f[0]:.2f},{f[1]:.2f},{f[2]:.2f}) base {base} | {cs}')
