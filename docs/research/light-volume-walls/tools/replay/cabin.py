"""Research tool code of #47: which reader lets the nose's back-side glow (+10.4 in the films A - B) into the cabin floor.
From two dumps of the 1:41 frame (A the nose as it is, B #20's N1), for the 0.5 m and 1 m grids: the cells that hold the
cabin floor, the left wall and the console (plates found by their normal and camera-relative place), and A - B of the
GPU's filtered diffuse lobes
  - of their cell faces with surface (the plate's own side),
  - of the same side of their 26 neighbors where that side holds no surface,
and a pixel-like read at each plate's mean point moved 0.45 cell along its normal (volume_receive.glsl: the trilinear
blend of 8 cells' lobes), split into the part from cell faces with surface and the part from those without.
usage: cabin.py <dump prefix A> <dump prefix B>"""
import sys, os
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from replay import *

REGIONS = {
    "cabin floor": lambda p, n: n[1] > 0.8 and -2.3 < p[1] < -1.1 and -3.5 < p[2] < 1.0,
    "left wall": lambda p, n: n[0] > 0.7 and p[0] < -0.4 and -2.5 < p[1] < 0.8 and -3.5 < p[2] < 1.0,
    "console": lambda p, n: (n[2] > 0.5 or n[1] > 0.5) and -1.4 < p[1] < -0.1 and -2.6 < p[2] < -0.4 and abs(p[0]) < 1.2,
}

def lobe(v, l, c, side):
    i = first(l) + cell_index(l, c); o = v.FILT + 4 * (i * 12 + side)
    return v.F[o:o + 3].astype(float)

def side_of_normal(n):
    a = int(np.argmax(abs(n))); return 2 * a + (1 if n[a] < 0 else 0)

def has_surface(v, l, c, side):
    k = bucket(l, c, side); return v.area_normal(k)[3] > 0

def luma(x): return float(x @ np.array([0.2126, 0.7152, 0.0722]))

A, B = Volume(sys.argv[1]), Volume(sys.argv[2])
counts = A.W[(A.LINKS + 4 * CELLS * 27 + 440 + CELLS + 4 * CELLS * 6):][:8]
print(f"plate counts A: {list(counts[:4])} {list(counts[4:8])}")
for l in (1, 2):
    corner, w = A.grid(l)
    print(f"== level {l} ({w} m cells), grid corner {np.round(corner, 3)}")
    for name, test in REGIONS.items():
        cells = {}
        for i in range(side_of(l) ** 3):
            c = np.array(coords(l, i))
            for side in range(6):
                P = A.bucket_plate(l, c, side)
                if P is None: continue
                p = A.world(l, c, P.p)
                if test(p, P.n): cells[(tuple(c), side)] = (P, p)
        if not cells:
            print(f"  {name}: no plates"); continue
        own = [lobe(A, l, np.array(c), s) - lobe(B, l, np.array(c), s) for (c, s) in cells]
        base = [lobe(B, l, np.array(c), s) for (c, s) in cells]
        open_ = []; seen = set()
        for (c, s) in cells:
            for q in box(np.array([-1] * 3), np.array([1] * 3)):
                d = tuple(np.array(c) + q)
                if (d, s) in seen or not within(l, d) or has_surface(A, l, np.array(d), s): continue
                seen.add((d, s)); open_.append(lobe(A, l, np.array(d), s) - lobe(B, l, np.array(d), s))
        # The pixel-like read at each plate.
        sp = op = 0.0; total_b = 0.0
        for (c, s), (P, p) in cells.items():
            q = np.array(c) + P.p + 0.45 * P.n; local = q - 0.5; b0 = np.floor(local).astype(int); f = local - b0
            for d in np.ndindex(2, 2, 2):
                wt = np.prod([f[k] if d[k] else 1 - f[k] for k in range(3)])
                cc = b0 + np.array(d)
                if wt == 0 or not within(l, cc): continue
                ss = side_of_normal(P.n); diff = luma(lobe(A, l, cc, ss) - lobe(B, l, cc, ss)) * wt
                total_b += luma(lobe(B, l, cc, ss)) * wt
                if has_surface(A, l, cc, ss): sp += diff
                else: op += diff
        nf = len(cells)
        print(f"  {name}: {nf} cell faces with surface; mean A-B luma of their own lobes {np.mean([luma(x) for x in own]):.4f} "
              f"(B {np.mean([luma(x) for x in base]):.4f}); of {len(open_)} open neighbor faces {np.mean([luma(x) for x in open_]) if open_ else 0:.4f}; "
              f"pixel-like read A-B {(sp + op) / nf:.4f} of B {total_b / nf:.4f}: from faces with surface {sp / nf:.4f}, without {op / nf:.4f}")
