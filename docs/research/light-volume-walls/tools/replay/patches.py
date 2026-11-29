"""Research tool code of #47 for #59: the block-shaped patches above the nose lamps in the middle lamp still (the 0.5 m
grid). Under rule (e), the replay sweeps the 1 m and the 0.5 m grid of the dump; for each given cell face, it prints the
GPU's filtered lobe beside the replay's, then the directions and taps that bring most of the lobe: the upwind cell's
outgoing light times the link's pass share, and the light that the link's sending plates show, with those plates.
An argument out:l:x,y,z:d prints that cell's outgoing light along direction d instead, split by its taps and their senders.
usage: patches.py <dump prefix> <eye x,y,z> l:x,y,z:side|out:l:x,y,z:d ..."""
import sys, os
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from replay import *
v = Volume(sys.argv[1], "r1b"); EYE = np.array([float(x) for x in sys.argv[2].split(",")]); R = Rules(v, "col")
LUM = np.array([0.2126, 0.7152, 0.0722])
faces = [(int(a), np.array([int(x) for x in b.split(",")]), int(s)) for a, b, s in (f.split(":") for f in sys.argv[3:] if not f.startswith("out:"))]
outs = [(int(a), np.array([int(x) for x in b.split(",")]), int(s)) for _, a, b, s in (f.split(":") for f in sys.argv[3:] if f.startswith("out:"))]
for l in sorted({f[0] for f in faces + outs} | {2}, reverse=True):
    if l >= min(f[0] for f in faces + outs): R.sweep(l)
def gpu_lobe(l, c, side):
    i = first(l) + cell_index(l, c); o = v.FILT + 4 * (i * 12 + side); return float(v.F[o])
def where(l, k):
    c = np.array(coords(l, k // 6 - first(l))); P = v.bucket_plate(l, c, k % 6)
    return f"cell {tuple(int(x) for x in c)} side {k % 6} at {np.round(v.world(l, c, P.p) + EYE, 2)} normal {np.round(P.n, 2)} light {v.light(k):.3f}"
for l, c, side in faces:
    n = np.zeros(3); n[side // 2] = 1 if side % 2 == 0 else -1
    own = [P for P in v.plates(l, c) if P.k == bucket(l, c, side)]
    print(f"== level {l} cell {tuple(c)} side {side} ({'with' if own else 'without'} surface; cell center {np.round(v.world(l, c, np.array([0.5] * 3)) + EYE, 2)}): GPU lobe red {gpu_lobe(l, c, side):.4f}, replay {R.lobe(l, c, side):.4f}")
    terms = []
    for d in range(DIRS):
        st = STEPS[d]; cos = float(-(st / np.linalg.norm(st)) @ n)
        if cos <= 0: continue
        for f, off in TAPS[d]:
            if f == 0: continue
            if own:
                if off[side // 2] == 0: continue
                P = own[0]; lk = R.link(l, c, off + REF, P.p + P.n / 64, np.minimum(off, 0), np.maximum(off, 0), P.k)
                shown, passing, dark = R.link_light(lk, d)
                up = R.outgoing_at(l, c + off, c, d)
            else:
                lk = R.neighbor(l, c, off); shown, passing, dark = R.link_light(lk, d); up = R.outgoing_at(l, c + off, c, d)
            terms.append((cos * f * (passing * up + shown), d, tuple(int(x) for x in off), passing, up, shown, lk[1]))
    terms.sort(key=lambda t: -t[0])
    for t, d, off, passing, up, shown, senders in terms[:4]:
        print(f"   dir {d} step {tuple(int(x) for x in STEPS[d])} tap {off}: cos x weight x light {t:.4f}; pass {passing:.2f} x upwind {up:.4f}, shown {shown:.4f}" +
              "".join(f"\n      sends {s:.2f}: {where(l, k)}" for s, k in senders))
for l, c, d in outs:
    print(f"== level {l} cell {tuple(int(x) for x in c)} (center {np.round(v.world(l, c, np.array([0.5] * 3)) + EYE, 2)}) outgoing along dir {d} step {tuple(int(x) for x in STEPS[d])}: replay {R.out[l][d][cell_index(l, c)]:.4f}")
    for f, off in TAPS[d]:
        if f == 0: continue
        lk = R.neighbor(l, c, off); shown, passing, dark = R.link_light(lk, d); up = R.outgoing_at(l, c + off, c, d)
        print(f"   tap {tuple(int(x) for x in off)} weight {f:.3f}: pass {passing:.2f} x upwind {up:.4f}, shown {shown:.4f}" +
              "".join(f"\n      sends {sh:.2f}: {where(l, k)}" for sh, k in lk[1]))
