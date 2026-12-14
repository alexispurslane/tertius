# frames.py <dir> <tags comma list> <first> <count>: per frame of each film's cache, the mean level of the kept part
# (x 760-1000), of the revealed part (x 1030-1280) and of three bands of 40 columns in it.
import sys, os, numpy as np
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from lib377 import strips
d, tags, first, count = sys.argv[1], sys.argv[2].split(','), int(sys.argv[3]), int(sys.argv[4])
A = [strips(f"{d}/{t}.mkv") for t in tags]
print("frame after the turn | " + " | ".join(f"{t}: kept revealed b1 b2 b3" for t in tags))
for f in range(first, first + count):
    print(f"{f - 60:+5d} | " + " | ".join(f"{a[f, 760:1000].mean():6.1f} {a[f, 1030:1280].mean():6.1f} {a[f, 1040:1080].mean():6.1f} {a[f, 1120:1160].mean():6.1f} {a[f, 1200:1240].mean():6.1f}" for a in A))
for t, a in zip(tags, A):
    r = a[60:240, 1030:1280].mean(1); k = a[60:240, 760:1000].mean(1)
    ac = [np.corrcoef(r[:-l], r[l:])[0, 1] for l in (1, 2, 3, 4, 8, 16, 32)]
    print(f"{t}: revealed part's mean over frames 0-179: spread {r.std():.2f}; its correlation with itself 1, 2, 3, 4, 8, 16 and 32 frames later: " + " ".join(f"{x:+.2f}" for x in ac) + f"; with the kept part in the same frame: {np.corrcoef(r, k)[0, 1]:+.2f}")
