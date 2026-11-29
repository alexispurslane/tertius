"""Research tool code of #47 for #59: what one small flat plate sends along each of the volume's 32 directions under
rules (e) (col), q0 and q of replay.py, against the right amount of a flat diffuse emitter.

The plate is alone in an empty grid, so every place sees every end (sees = 1) and nothing caps or drops a share. It lies
in cell X = (0, 0, 0). For direction d, tap (f, off) and every cell c whose link of that tap examines X (X - c in the box
of the tap), the link runs from c + off's reference point to c's reference point, as in Rules.link. The plate sends on it
when the path crosses its plane from behind inside its column, with the rule's share; the sweep reads the share only
when areaNormal . step > 0 (Rules.link_light), and rule q scales a plate's shares in each cell c so that their weighted
sum is main's share (Rules.q_scales). Rule qp, not in replay.py, is the per-plate form of q: one scale per plate and
direction over all the cells where it sends, so that its whole weighted sum along d is main's share. Rule qe (replay.py)
keeps (e)'s shares and scales them at the read by main's share over their mean over places (expected_scale).

sent(d) = the sum over those cells and taps of f x share (x the scale of q): the light that the plate puts into the
sweep's beams along d, per unit of its light, in the sweep's unit.
right(d) = max(0, A . step / max|step|): the power that a flat diffuse emitter of area vector A (cell units) sends
along d, over the cross-section of one cell's beam along d (the sweep moves one cell along d's major axis per step,
so a beam crosses a unit face perpendicular to that axis; its cross-section perpendicular to d is |d[m]| / |d|).
The whole sent power is the sum over the 32 directions with equal weights, as the lobe sums them.

usage: plate_sends.py [positions per axis]"""
import sys, os, itertools
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from replay import STEPS, TAPS, REF, DIRS, box, expected_scale
import numpy as np

N = int(sys.argv[1]) if len(sys.argv) > 1 and __name__ == "__main__" else 8
AREA = 0.25  # cell units: a card of half a cell by half a cell


def sends(n, p, rule):
    """sent(d) for d in 0..31 of a plate of unit normal n and mean point p (cell units, in X = 0)."""
    n = n / np.linalg.norm(n); A = AREA * n; axis = int(np.argmax(abs(A))); offset = float(p @ n)
    front = lambda x: float(x @ n) >= offset
    out = np.zeros(DIRS)
    for d in range(DIRS):
        st = STEPS[d].astype(float)
        if A @ st <= 0: continue  # the sweep's read skips a plate that faces away from d
        main = max(0.0, float(A @ (st / np.max(np.abs(st)))))
        per_cell = {}
        for f, off in TAPS[d]:
            if f == 0: continue
            for q in box(np.minimum(off, 0), np.maximum(off, 0)):
                # Cell c = X - q examines X at offset q; in X's frame the path runs from off + REF - q to REF - q.
                a, b = off + REF - q, REF - q
                if not (front(b) and not front(a)): continue
                sa = float(a @ n) - offset; sb = float(b @ n) - offset; hit = a + sa / (sa - sb) * (b - a)
                inside = (hit >= 0) & (hit <= 1); inside[axis] = True
                if not inside.all(): continue
                share = min(1.0, abs(A[axis])) if rule in ("col", "qp", "qe") else min(1.0, max(0.0, float(A @ -off)))
                if share > 0: per_cell.setdefault(tuple(-q), []).append((f, share))
        for taps in per_cell.values():
            weighted = sum(f * s for f, s in taps)
            out[d] += main if rule == "q" else weighted * (expected_scale(A, d) if rule == "qe" else 1.0)
        if rule == "qp" and per_cell: out[d] = main
    return out


def right(n):
    n = n / np.linalg.norm(n); A = AREA * n
    return np.array([max(0.0, float(A @ (s / np.max(np.abs(s))))) for s in (st.astype(float) for st in STEPS)])


def main_rule(n):
    """Main's source rule: dot(areaNormal, step / max|step|), divided by max(1, front); one small plate, front < 1."""
    return right(n)


if __name__ == "__main__":
    TILTS = {"aligned (0, 0, 1)": np.array([0, 0, 1.0]),
             "30 degrees (0.5, 0, 0.866)": np.array([0.5, 0, np.sqrt(3) / 2]),
             "lamp (0.41, 0.26, -0.87)": np.array([0.41, 0.26, -0.87])}
    grid = (np.arange(N) + 0.5) / N
    print(f"one plate of area {AREA} cell^2 at {N}^3 places in its cell; ratios over the right amount of each direction")
    for name, n in TILTS.items():
        r = right(n); assert np.allclose(main_rule(n), r)
        print(f"== {name}: right amount sum over 32 directions {r.sum():.4f}; main's rule equals it in every direction")
        for rule in ("col", "q0", "q", "qp", "qe"):
            all_s = np.array([sends(n, np.array(p), rule) for p in itertools.product(grid, grid, grid)])
            mean = all_s.mean(0); whole = mean.sum() / r.sum()
            each = all_s.sum(1) / r.sum()
            pos = r > 0; ratio = mean[pos] / r[pos]; dmax = int(np.flatnonzero(pos)[np.argmax(ratio)])
            dmin = int(np.flatnonzero(pos)[np.argmin(ratio)])
            stray = [(d, tuple(STEPS[d]), round(float(mean[d]), 4)) for d in range(DIRS) if r[d] == 0 and mean[d] > 1e-9]
            print(f"  {rule:4}: whole sent power / right {whole:.3f} (over places {each.min():.3f} to {each.max():.3f}); "
                  f"largest direction ratio {ratio.max():.3f} at d {dmax} {tuple(STEPS[dmax])} (right {r[dmax]:.4f}, sent {mean[dmax]:.4f}); "
                  f"smallest {ratio.min():.3f} at d {dmin} {tuple(STEPS[dmin])}; sent where right is 0: {stray or 'none'}")
