import sys
sys.path.insert(0, "tools")
from replay import *
v = Volume(sys.argv[1], "estimate"); r1 = Volume(sys.argv[1], sys.argv[2] if len(sys.argv) > 2 else "r1")
PF = v.LINKS + 4 * CELLS * 27 + 440; PE = PF + CELLS
bad = n = 0
for l in range(LEVELS):
    for i in range(side_of(l) ** 3):
        c = coords(l, i)
        for P in r1.plates(l, np.array(c)):
            n += 1; e = v.W[PE + 4 * P.k: PE + 4 * P.k + 4]
            lo = np.array([e[0] & 65535, e[0] >> 16]) / 65535; hi = np.array([e[1] & 65535, e[1] >> 16]) / 65535
            gpu = np.concatenate([lo, hi]); cover = np.array([e[2]], dtype=np.uint32).view(np.float32)[0]
            if np.abs(gpu - P.ext).max() > 1e-3 or abs(cover - P.cover) > 1e-3:
                bad += 1
                if bad <= 8: print(f"level {l} cell {c} bucket side {P.k % 6}: gpu {gpu.round(3)} cover {cover:.3f} moved {e[3]}; python {P.ext.round(3)} cover {P.cover:.3f}")
print(f"{bad} of {n} plates differ")
c = v.W[PE + 4 * CELLS * 6:][:8]
print("plate counts", c)
