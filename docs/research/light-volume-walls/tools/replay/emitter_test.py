"""Research tool code of #63: the projected-area sum of a tilted card for receivers that are planes across the grid's
axes. It is the arithmetic of the rule that a surface sends its area projected on each direction, before the source
pass caps a cell at one cell face of area (source / max(1, front) in volume_source.comp) and before the card's own
cells absorb part of each other's light (clear). It models neither, so its numbers are not main's amounts. No test uses
it yet: the tests of VolumeSurfaceReadTests compare with quadrature over a finite read square (tilted_answers.py). It
is kept as the reference that a later rule's per-direction amounts can be summed against.

The emitter is a square card of side S cells and light 1, with unit normal n, in a dark grid. Each receiver is a large
one-sided plane perpendicular to one axis, two cells from the card's center, facing the card:
  normal   : across the card's main axis, on its front side;
  grazing  : across the axis of the card's tilt, on the side that the card's front faces away from;
  behind   : across the card's main axis, on its back side.
A receiver catches the beams of the directions d that move toward it. Its known answer is the sum over its cells of
its face lobe:
  answer = (1 / C) sum over those d of cos(d) right(d) |d[m]| / |d[r]|
where right(d) = max(0, A . step / max|step|) for the card's area vector A (cell units), the card's projected area
along d, cos(d) = the cosine between -d and the receiver's normal, C = the sum of cos(d) over
the face's hemisphere (the lobe's own normalization), m = d's major axis and r = the receiver's axis: a beam along d
crosses |d[m]| / |d[r]| cells of one layer across r. The behind receiver is an infinite plane, and part of it lies in
front of a tilted card's plane, so its answer is not 0: the directions that leave the card's front and move across its
main axis toward the back reach it (0.18 for a 2 x 2 card tilted 30 degrees). The 32 directions are directionStep of
volume.glsl.
The parked branch t3/light-volume-wall-sides holds the fuller form of this tool, which also gives the spread of the
walls' rules around these answers. usage: emitter_test.py [card sides, default 1,2,4]"""
import sys
import numpy as np

SIDES = [int(x) for x in sys.argv[1].split(",")] if len(sys.argv) > 1 else [1, 2, 4]


def direction_step(d):
    """directionStep of volume.glsl: four directions per octant, one diagonal and three tilted toward the axes."""
    octant, major = d // 4, d % 4
    v = np.ones(3, dtype=int)
    if major < 3:
        v[major] = 3
    return v * (1 - 2 * np.array([octant & 1, (octant >> 1) & 1, octant >> 2]))


STEPS = [direction_step(d).astype(float) for d in range(32)]


def receivers(n):
    ax = int(np.argmax(abs(n))); tilt = int(np.argsort(abs(n))[1])
    return {"normal": (ax, np.sign(n[ax])), "grazing": (tilt, -np.sign(n[tilt])), "behind": (ax, -np.sign(n[ax]))}


def answer(amounts, r_axis, r_side):
    """amounts[d]: what moves along d; the receiver lies on side r_side of the card across axis r_axis, facing it."""
    face = np.zeros(3); face[r_axis] = -r_side
    cos = np.array([float(-(s / np.linalg.norm(s)) @ face) for s in STEPS])
    total = 0.0
    for d, st in enumerate(STEPS):
        if np.sign(st[r_axis]) != r_side or cos[d] <= 0: continue
        total += cos[d] * amounts[d] * np.max(np.abs(st)) / abs(st[r_axis])
    return total / cos[cos > 0].sum()


TILTS = {"30 degrees (0.5, 0, 0.866)": np.array([0.5, 0, np.sqrt(3) / 2]), "lamp (0.41, 0.26, -0.87)": np.array([0.41, 0.26, -0.87])}
for side in SIDES:
    for name, n in TILTS.items():
        n = n / np.linalg.norm(n)
        right = np.array([max(0.0, float(side * side * n @ (s / np.max(np.abs(s))))) for s in STEPS])
        print(f"card {side} x {side} cells, {name}: " + "; ".join(
            f"{k} known {answer(right, *r):.4f}" for k, r in receivers(n).items()), flush=True)
