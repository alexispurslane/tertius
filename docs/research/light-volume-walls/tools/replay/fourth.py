import sys
sys.path.insert(0, "tools")
import replay
from replay import *
for rule in ("new", "col"):
    v = Volume("wash-slanted", "r1b"); R = Rules(v, rule); replay.FOUND.clear(); n = 0
    for l in range(LEVELS):
        for i in range(side_of(l) ** 3):
            c = np.array(coords(l, i))
            for off in [np.array(o) - 1 for o in np.ndindex(3, 3, 3)]:
                if off.any():
                    lk = R.neighbor(l, c, off)
                    if rule == "new" and len(lk[1]) > 3: n += 1
    many = sum(1 for f in replay.FOUND if f > 3)
    print(f"slanted wash, rule {rule}: links with more than three sending plates: {many}")
