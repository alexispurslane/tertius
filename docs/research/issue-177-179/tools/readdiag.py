# readdiag.py <bin> <width> <samples> [verbose sample ids]: the blocker readout of each sample.
import sys, numpy as np
a = np.fromfile(sys.argv[1], dtype=np.float32).reshape(-1, 4)
N = int(sys.argv[3]); verbose = set(map(int, sys.argv[4:]))
HEAD, LH, CR = 4, 4, 4; LR = LH + 16 * CR + 1; SR = HEAD + 3 * LR
for i in range(N):
    r = a[i * SR:(i + 1) * SR]
    if r[0, 3] < 0:
        print(i, 'not traced'); continue
    q = int(r[3, 3]); qx, qy = q % 10000, q // 10000
    pos, n, blind, d = r[0, :3], r[1, :3], r[1, 3], r[2]
    line = f"{i:3d} px({qx},{qy}) blind {blind:.3f} d {0.2126*d[0]+0.7152*d[1]+0.0722*d[2]:.4f} n ({n[0]:+.2f},{n[1]:+.2f},{n[2]:+.2f}) |"
    for L in range(3):
        b = r[HEAD + L * LR:]
        share, so, sb, act = b[0]; wx, wy, rem, bl = b[1]; st0 = b[2, :3]; gap = b[2, 3]; st1 = b[3, :3]; sg = b[3, 3]
        own = [b[LH + c * CR] for c in range(8)]
        ct, cc, cbx, cs = b[LH + 16 * CR]
        line += f" L{L} sh{share:.2f} so{so:.2f} sb{sb:.2f} w({wx:.2f},{wy:.2f}) gap{gap*100:5.1f}cm sg{int(sg)} cand{ct*100:5.1f}cm cov{cc:.2f} box{cbx:+.2f} |"
    print(line)
    if i in verbose:
        print(f"    pos {pos} n {n}")
        for L in range(3):
            b = r[HEAD + L * LR:]
            st0 = b[2, :3]; gap = b[2, 3]; st1 = b[3, :3]
            print(f"   L{L} own start off {np.dot(st0-pos, n)*100:.2f} cm along n, gap {gap*100:.2f} cm; handed start off {np.dot(st1-pos, n)*100:.2f} cm")
            for k in range(2):
                for c in range(8):
                    cr = b[LH + (k * 8 + c) * CR: LH + (k * 8 + c + 1) * CR]
                    sh, wt, fr, blk = cr[0]; place = cr[1, :3]; ls = int(cr[1, 3]); cell = cr[2, :3]; cb = cr[2, 3]; fp = cr[3, :3]
                    if fr < 0.5 or wt <= 0: continue
                    t = '' if blk <= 0 else f" blocked {blk:.2f} by L{ls//100} slot {ls%100} cell {cell.astype(int)} at {np.dot(place-pos,n)*100:.1f} cm along n, {np.linalg.norm(place-pos)*100:.1f} cm away, cover {cb%10:.3f} bend {cb//10/10:.2f}"
                    print(f"     {'own ' if k==0 else 'hand'} c{c} w{wt:.3f} share {sh:.3f}{t}")
