# parts.py <dir> <variant> <seeds comma list>: splits the light of films <dir>/<variant>-{turn,control}-s<seed>.mkv after
# the turn (frame 60 of the caches) into a fast part and a slow part, in display levels.
#   fast: the spread of the frame-to-frame change of a band's mean level, over sqrt 2, in the control (frames 0 to 179
#         after the turn). Bands: 9 columns (x 1013-1021), 40 columns (x 1025-1065) and the revealed part (x 1030-1280),
#         each over the rows y 380-600.
#   slow: the turn's film less the control's, in the revealed part and in the kept part (x 760-1000), by window.
#   blotch: the spread over the 8 x 8 blocks of the revealed part (x 1032-1280, y 376-600) of the turn's film less the
#         control's, after its mean over the part is taken out, by window (the mean over the window's frames of the
#         spread of each frame).
import sys, os, numpy as np
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from lib377 import strips, blocks, W
d, variant, seeds = sys.argv[1], sys.argv[2], sys.argv[3].split(',')
head = " ".join(f"{f'{a}-{b-1}':>8s}" for a, b in W)
print(f"== {variant} ==")
for s in seeds:
    t, c = strips(f"{d}/{variant}-turn-s{s}.mkv"), strips(f"{d}/{variant}-control-s{s}.mkv")
    fast = lambda a, lo, hi: np.diff(a[60:240, lo:hi].mean(1)).std() / np.sqrt(2)
    print(f"seed {s:>4s} fast part, control: 9 columns {fast(c, 1013, 1022):5.2f}, 40 columns {fast(c, 1025, 1065):5.2f}, revealed part {fast(c, 1030, 1280):5.2f}"
          f" | turn: {fast(t, 1013, 1022):5.2f} {fast(t, 1025, 1065):5.2f} {fast(t, 1030, 1280):5.2f} | level {c[60:240, 1030:1280].mean():6.1f}")
print(f"{'':30s}{head}")
for s in seeds:
    t, c = strips(f"{d}/{variant}-turn-s{s}.mkv"), strips(f"{d}/{variant}-control-s{s}.mkv")
    df = (t - c)[60:]
    print(f"seed {s:>4s} slow, revealed part  " + " ".join(f"{df[a:b, 1030:1280].mean():+8.2f}" for a, b in W))
    print(f"seed {s:>4s} slow, kept part      " + " ".join(f"{df[a:b, 760:1000].mean():+8.2f}" for a, b in W))
for s in seeds:
    t, c = blocks(f"{d}/{variant}-turn-s{s}.mkv"), blocks(f"{d}/{variant}-control-s{s}.mkv")
    df = (t - c)[60:, 47:75, 129:160]
    sp = (df - df.mean((1, 2), keepdims=True)).std((1, 2))
    print(f"seed {s:>4s} blotch, turn-control " + " ".join(f"{sp[a:b].mean():8.2f}" for a, b in W))
if len(seeds) > 1:
    cs = [blocks(f"{d}/{variant}-control-s{s}.mkv")[60:, 47:75, 129:160] for s in seeds]
    sp = []
    for i in range(len(cs)):
        for j in range(i + 1, len(cs)):
            df = cs[i] - cs[j]
            sp.append((df - df.mean((1, 2), keepdims=True)).std((1, 2)))
    sp = np.array(sp)
    print(f"blotch, control pairs, mean   " + " ".join(f"{sp[:, a:b].mean():8.2f}" for a, b in W))
