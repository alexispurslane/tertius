# edge.py <dir> <seeds> <variants...>: the edge step, the level in the columns x 1013-1021 minus x 1000-1008 (y 380-600),
# turn minus control, per window of frames after the turn. The reveal line lies at x 1010-1012.
import sys, numpy as np
d, seeds = sys.argv[1], sys.argv[2].split(",")
W = ((0, 5), (5, 10), (10, 15), (15, 30), (30, 60), (60, 120), (120, 180))
print("                              " + "".join(f"{a:>4d}-{b-1:<4d}" for a, b in W))
for v in sys.argv[3:]:
    rows = []
    for s in seeds:
        c = np.load(f"{d}/{v}-control-s{s}.mkv.strips1140.npy"); t = np.load(f"{d}/{v}-turn-s{s}.mkv.strips1140.npy")
        e = lambda a: a[:, 1013:1022].mean(1) - a[:, 1000:1009].mean(1)
        dd = e(t) - e(c)
        rows.append([dd[60 + a:60 + b].mean() for a, b in W])
        print(f"{v} edge step seed {s:>4s}       " + "".join(f"{x:+8.2f} " for x in rows[-1]))
    r = np.array(rows)
    print(f"{v} edge step mean            " + "".join(f"{x:+8.2f} " for x in r.mean(0)))
    print(f"{v} edge step rms             " + "".join(f"{x:8.2f} " for x in np.sqrt((r ** 2).mean(0))))
    # the same measure between the controls of two seeds
    cs = [np.load(f"{d}/{v}-control-s{s}.mkv.strips1140.npy") for s in seeds]
    pr = []
    for i in range(len(cs)):
        for j in range(i + 1, len(cs)):
            dd = (cs[i][:, 1013:1022].mean(1) - cs[i][:, 1000:1009].mean(1)) - (cs[j][:, 1013:1022].mean(1) - cs[j][:, 1000:1009].mean(1))
            pr.append([dd[60 + a:60 + b].mean() for a, b in W])
    pr = np.array(pr)
    print(f"{v} control pairs, largest    " + "".join(f"{x:8.2f} " for x in np.abs(pr).max(0)))
    print(f"{v} control pairs, rms        " + "".join(f"{x:8.2f} " for x in np.sqrt((pr ** 2).mean(0))))
