"""Research tool code of #47: the count of links with more than three sending plates in a dump, per rule.
usage: many.py <dump prefix> rule ..."""
import sys, os
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import replay
from replay import *
for rule in sys.argv[2:]:
    v = Volume(sys.argv[1], "r1b"); R = Rules(v, rule); replay.MANY.clear(); replay.FOUND.clear()
    for l in range(LEVELS):
        for i in range(side_of(l) ** 3):
            c = np.array(coords(l, i))
            for off in [np.array(o) - 1 for o in np.ndindex(3, 3, 3)]:
                if off.any(): R.neighbor(l, c, off)
    print(f"{sys.argv[1]} {rule}: stored links with more than three senders {len(replay.MANY)}, most senders {max(replay.FOUND or [0])}", flush=True)
