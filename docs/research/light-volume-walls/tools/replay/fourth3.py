"""Research tool code of #47: the stored links with more than three sending plates in a dump (rule (e), extents R1b), and
the share of their sent light that the store drops. usage: fourth3.py <dump prefix>"""
import sys, os
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import replay
from replay import *
v = Volume(sys.argv[1], "r1b"); R = Rules(v, "col"); replay.MANY.clear()
for l in range(LEVELS):
    for i in range(side_of(l) ** 3):
        c = np.array(coords(l, i))
        for off in [np.array(o) - 1 for o in np.ndindex(3, 3, 3)]:
            if off.any(): R.neighbor(l, c, off)
    print(f"level {l} done: {len(replay.MANY)} so far", flush=True)
drops = [sum(s for s, _ in m[3][3:]) for m in replay.MANY]; sums = [sum(s for s, _ in m[3]) for m in replay.MANY]
print(f"links with more than three senders: {len(drops)}; by level {[sum(1 for m in replay.MANY if m[0] == l) for l in range(LEVELS)]}")
if drops:
    rel = np.array(drops) / np.array(sums)
    print(f"dropped sent share per link: mean {np.mean(drops):.4f}, largest {max(drops):.4f}; of the link's sent light: mean {rel.mean():.1%}, largest {rel.max():.1%}; senders per link up to {max(len(m[3]) for m in replay.MANY)}")
