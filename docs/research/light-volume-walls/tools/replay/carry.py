import sys
sys.path.insert(0, "tools")
import replay
from replay import *
v = Volume("strips1", "r1b"); R = Rules(v, "new"); target = bucket(1, (9, 5, 5), 5)
for dz in (0, -1):
    for dx in (-1, 0, 1):
        for dy in (-1, 0, 1):
            c = np.array([9 + dx, 5 + dy, 5 + dz])
            for off in [np.array(o) for o in np.ndindex(3, 3, 3)]:
                off = off - 1
                if not off.any(): continue
                passing, senders = R.neighbor(1, c, off)
                for share, k in senders:
                    if k == target: print(f"link into {tuple(c)} from offset {tuple(off)}: sends {share:.3f}, pass {passing:.3f}")
for name in ("wash", "shifted"):
    for rule, ext in (("old", "estimate"), ("new", "r1b")):
        v = Volume(name, ext); R = Rules(v, rule); replay.TESTS[0] = 0; links = 0
        for l in range(LEVELS):
            for i in range(side_of(l) ** 3):
                c = np.array(coords(l, i))
                for off in [np.array(o) - 1 for o in np.ndindex(3, 3, 3)]:
                    if off.any(): R.neighbor(l, c, off); links += 1
        print(f"{name} {rule}/{ext}: plate tests of the link pass {replay.TESTS[0]} over {links} links")
