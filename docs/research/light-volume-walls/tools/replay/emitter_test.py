"""Research tool code of #47 for #59: the known answers of the tilted-emitter test, by arithmetic, and the spread that
rule qe gives around them by the card's place in the grid.

The emitter is a square card of side S cells and light 1, with unit normal n, in a dark grid. The grid's cells cut it
into pieces; each piece is one plate (its area vector and mean point, from a fine sampling of the card). Each receiver
is a large one-sided plane perpendicular to one axis, two cells from the card's center, facing the card:
  normal   : across the card's main axis, on its front side;
  grazing  : across the axis of the card's tilt, on the side that the card's front faces away from;
  behind   : across the card's main axis, on its back side.
A receiver catches the beams of the directions d that move toward it. Its known answer is the sum over its cells of
its face lobe:
  answer = (1 / C) sum over those d of cos(d) right(d) |d[m]| / |d[r]|
where right(d) = max(0, A . step / max|step|) for the card's area vector A (cell units), cos(d) = the cosine between
-d and the receiver's normal, C = the sum of cos(d) over the face's hemisphere (the lobe's own normalization),
m = d's major axis and r = the receiver's axis: a beam along d crosses |d[m]| / |d[r]| cells of one layer across r.
The behind receiver's answer is 0: no direction with right(d) > 0 moves toward it.
A rule's spread: the same sum with each direction's sent amount of the card's pieces under the rule (plate_sends.sends) in place
of right(d), over random places of the card. usage: emitter_test.py [cards per tilt] [rules, default qe] [card sides, default 1,2,4]"""
import sys, os
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from replay import STEPS, DIRS, major
from plate_sends import sends, AREA
import plate_sends
import numpy as np

COUNT = int(sys.argv[1]) if len(sys.argv) > 1 else 40
RULES = sys.argv[2].split(",") if len(sys.argv) > 2 else ["qe"]
SIDES = [int(x) for x in sys.argv[3].split(",")] if len(sys.argv) > 3 else [1, 2, 4]
rng = np.random.default_rng(47)


def pieces(n, side, center, fine=24):
    """[(area vector, mean point in its cell, cell)] of a square card of side `side` cells."""
    n = n / np.linalg.norm(n); u = np.cross(n, [0, 1, 0] if abs(n[1]) < 0.9 else [1, 0, 0]); u /= np.linalg.norm(u)
    v = np.cross(n, u); g = (np.arange(fine * side) + 0.5) / fine - side / 2; out = {}
    for a in g:
        for b in g:
            p = center + a * u + b * v; c = tuple(np.floor(p).astype(int)); e = out.setdefault(c, [0.0, np.zeros(3)])
            e[0] += 1 / fine ** 2; e[1] += p - np.array(c)
    return [(w * n, s / (w * fine ** 2), c) for c, (w, s) in out.items()]


def receivers(n):
    ax = int(np.argmax(abs(n))); tilt = int(np.argsort(abs(n))[1])
    return {"normal": (ax, np.sign(n[ax])), "grazing": (tilt, -np.sign(n[tilt])), "behind": (ax, -np.sign(n[ax]))}


def answer(amounts, r_axis, r_side):
    """amounts[d]: what moves along d; the receiver lies on side r_side of the card across axis r_axis, facing it."""
    face = np.zeros(3); face[r_axis] = -r_side
    cos = np.array([float(-(s / np.linalg.norm(s)) @ face) for s in (st.astype(float) for st in STEPS)])
    C = cos[cos > 0].sum(); total = 0.0
    for d in range(DIRS):
        st = STEPS[d].astype(float)
        if np.sign(st[r_axis]) != r_side or cos[d] <= 0: continue
        total += cos[d] * amounts[d] * np.max(np.abs(st)) / abs(st[r_axis])
    return total / C


TILTS = {"30 degrees (0.5, 0, 0.866)": np.array([0.5, 0, np.sqrt(3) / 2]), "lamp (0.41, 0.26, -0.87)": np.array([0.41, 0.26, -0.87])}
for side, rule in [(s, r) for s in SIDES for r in RULES]:
    for name, n in TILTS.items():
        n = n / np.linalg.norm(n); right = np.array([max(0.0, float(side * side * n @ (s / np.max(np.abs(s))))) for s in (st.astype(float) for st in STEPS)])
        rs = receivers(n); known = {k: answer(right, *r) for k, r in rs.items()}
        ratios = {k: [] for k in rs}
        for _ in range(COUNT):
            sent = np.zeros(DIRS)
            for A, p, _c in pieces(n, side, rng.uniform(0, 1, 3) + 8):
                plate_sends.AREA = float(np.linalg.norm(A)); sent += sends(n, p, rule)
            for k, r in rs.items():
                got = answer(sent, *r); ratios[k].append(got / known[k] if known[k] > 0 else got)
        print(f"{rule}: card {side} x {side} cells, {name}: " + "; ".join(
            f"{k} known {known[k]:.4f}, sent/known {np.mean(v):.3f} (over places {np.min(v):.3f} to {np.max(v):.3f})" if known[k] > 0
            else f"{k} known 0, sent {np.max(v):.2e}" for k, v in ratios.items()), flush=True)
