import sys
sys.path.insert(0, "tools")
from replay import *
name, l = sys.argv[1], int(sys.argv[2]); v = Volume(name, "r1b"); R = Rules(v, "new")
L = v.W[v.LINKS: v.LINKS + 4 * CELLS * 27].reshape(CELLS, 27, 4)
corner, w = v.grid(l); lo = np.floor((v.lo - corner) / w).astype(int) - 1; hi = np.floor((v.hi - corner) / w).astype(int) + 1
bad = n = 0
for i in range(side_of(l) ** 3):
    c = np.array(coords(l, i))
    if (c < lo).any() or (c > hi).any(): continue
    cell = first(l) + i
    for slot in range(27):
        if slot == 13: continue
        off = np.array([slot % 3, slot // 3 % 3, slot // 9]) - 1
        passing, senders = R.neighbor(l, c, off)
        wd = L[cell, slot]; gp = (int(wd[0]) & 65535) / 65535; gs = (int(wd[0]) >> 16) & 3
        gsend = sorted([((int(wd[j + 1]) >> 17) / 32767, int(wd[j + 1]) & 131071) for j in range(gs)], reverse=True)
        psend = sorted(senders, reverse=True)[:3]
        n += 1
        same = abs(gp - passing) < 2e-3 and len(gsend) == len(psend) and all(abs(a[0] - b[0]) < 2e-3 and a[1] == b[1] for a, b in zip(gsend, psend))
        if not same:
            bad += 1
            if bad <= 6:
                print(f"cell {tuple(c)} offset {tuple(off)}: gpu pass {gp:.3f} senders {[(round(s, 3), k % 6, coords(l, k // 6 - first(l))) for s, k in gsend]}")
                print(f"{'':>30} py  pass {passing:.3f} senders {[(round(s, 3), k % 6, coords(l, k // 6 - first(l))) for s, k in psend]}")
print(f"{bad} of {n} links differ")
