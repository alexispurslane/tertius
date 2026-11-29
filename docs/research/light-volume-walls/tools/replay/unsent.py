"""Research tool code of #47: the lit plates that send on no stored link in a dump, under rule (e) with the store of
2026-11-29: their share of the lit plates' area and power (bounce 0: the glow and the lamps' direct light), and why no
stored link carries them, by count: no link crosses the plate's plane in its column from behind, the plate's place sees
no link's end, or the store drops it for three larger plates. With --eye x,y,z (the camera's eye in the cabin frame,
default the cockpit camera's) and --lamps, it also gives the two nose lamps' share: the lit plates within 0.75 m of each
lamp's center, their power share, the share of it that sends on no link, and the finest grid that holds the center.
usage: unsent.py <dump prefix> [--eye x,y,z] [--lamps]"""
import sys, os
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import replay
from replay import *
EYE = np.array([float(x) for x in sys.argv[sys.argv.index("--eye") + 1].split(",")]) if "--eye" in sys.argv else np.array([1.60, 1.15, -9.0])
v = Volume(sys.argv[1], "r1b"); R = Rules(v, "col"); replay.PLATES.clear()
for l in range(LEVELS):
    for i in range(side_of(l) ** 3):
        c = np.array(coords(l, i))
        for off in [np.array(o) - 1 for o in np.ndindex(3, 3, 3)]:
            if off.any(): R.neighbor(l, c, off)
LUM = np.array([0.2126, 0.7152, 0.0722])
lit = []; 
for l in range(LEVELS):
    for i in range(side_of(l) ** 3):
        c = np.array(coords(l, i))
        for side in range(6):
            k = bucket(l, c, side); an = v.area_normal(k)
            if an[3] <= 0: continue
            src = v.W[v.SURF + 16 * k + 8: v.SURF + 16 * k + 11].view(np.float32).astype(float)
            if not src.any(): continue
            power = float(src @ LUM) * (0.25 * 2 ** l) ** 2  # area-weighted radiance in face units, times the face's m^2
            area = an[3] / 4096 * (0.25 * 2 ** l) ** 2
            st = replay.PLATES.get(k, [0, 0, 0])
            reason = None if st[2] > 0 else ("no crossing" if st[0] == 0 else ("sees no end" if st[1] == 0 else "dropped by the store"))
            lit.append((l, tuple(int(x) for x in c), side, k, area, power, reason, st))
n = len(lit); un = [x for x in lit if x[6]]
A = sum(x[4] for x in lit); P = sum(x[5] for x in lit)
print(f"lit plates {n}, sending on no stored link {len(un)}; their area {sum(x[4] for x in un):.4f} of {A:.4f} m^2 ({sum(x[4] for x in un) / A:.2%}), power {sum(x[5] for x in un):.5g} of {P:.5g} ({sum(x[5] for x in un) / P:.2%})")
for r in ("no crossing", "sees no end", "dropped by the store"):
    sel = [x for x in un if x[6] == r]
    print(f"  {r}: {len(sel)} plates, area {sum(x[4] for x in sel) / A:.2%}, power {sum(x[5] for x in sel) / P:.2%}")
print("largest by power:")
for x in sorted(un, key=lambda x: -x[5])[:8]:
    l, c, side, k, area, power, reason, st = x; Pl = v.bucket_plate(l, np.array(c), side)
    print(f"  level {l} cell {c} side {side}: area {area:.4f} m^2, power share {power / P:.2%}, {reason} (crossings {st[0]}, seen {st[1]}), plate point {np.round(Pl.p, 3)}, normal {np.round(Pl.n, 2)}, world {np.round(v.world(l, c, Pl.p) + EYE, 2)}")
if "--lamps" in sys.argv:
    for name, at in (("port", np.array([-1.35, -1.8, -14.5])), ("starboard", np.array([1.35, -1.8, -14.5]))):
        near = []
        for x in lit:
            l, c, side, k, area, power, reason, st = x; Pl = v.bucket_plate(l, np.array(c), side)
            if np.linalg.norm(v.world(l, c, Pl.p) + EYE - at) < 0.75: near.append(x)
        finest = None
        for l in range(LEVELS):
            corner, w = v.grid(l); q = (at - EYE - corner) / w
            if np.all(q >= 0) and np.all(q < side_of(l)): finest = l; break
        pn = sum(x[5] for x in near); pu = sum(x[5] for x in near if x[6])
        levels = sorted({x[0] for x in near})
        print(f"lamp {name}: finest grid holding its center: level {finest} ({0.25 * 2 ** finest if finest is not None else None} m); lit plates within 0.75 m: {len(near)} (levels {levels}), power share {pn / P:.2%}, of which sending on no link {pu / P:.2%} ({len([x for x in near if x[6]])} plates)")
