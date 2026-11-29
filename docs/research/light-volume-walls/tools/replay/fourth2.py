import sys
sys.path.insert(0, "tools")
import replay
from replay import *
v = Volume("wash-slanted", "r1b"); R = Rules(v, "col"); replay.MANY.clear()
for l in range(LEVELS):
    for i in range(side_of(l) ** 3):
        c = np.array(coords(l, i))
        for off in [np.array(o) - 1 for o in np.ndindex(3, 3, 3)]:
            if off.any(): R.neighbor(l, c, off)
for l, c, at, senders, rect in replay.MANY:
    tot = sum(s for s, _ in senders)
    print(f"level {l} cell {c} at {np.round(at, 3)}: {len(senders)} senders, shares {[round(s, 4) for s, _ in senders]}, sum {tot:.4f}, rect pass {rect:.4f}; dropped {sum(s for s, _ in senders[3:]):.4f} = {sum(s for s, _ in senders[3:]) / tot:.1%} of the sent share")
    for s, k in senders:
        print(f"   bucket {k} (cell {k // 6}, side {k % 6}): {s:.4f}")
