# usage: analyze.py <report>... ; each I387 line holds the probe step's ms at frames change-6 .. change+5.
import sys, statistics as st
for path in sys.argv[1:]:
    rows = {}
    for line in open(path):
        if not line.startswith("I387 "): continue
        f = line.split()
        v = [float(x) for x in f[2:]]
        before, change = v[:6], v[6]
        rows.setdefault(f[1], []).append((max(before), statistics_med := st.median(before), change, max(before + [x for x in v[7:] if x == x])))
    print(f"== {path.rsplit('/',1)[-1]}")
    print(f"{'row':15} {'n':>3} {'before max min..max':>20} {'change min..max':>18} {'change/beforemax min..max':>26} {'fail@2x':>8} {'max frame overall':>18}")
    allratio = []
    for k, r in rows.items():
        bm = [x[0] for x in r]; ch = [x[2] for x in r]; ratio = [c / b for b, _, c, _ in r]; allratio += ratio
        fails = sum(1 for x in ratio if x >= 2)
        print(f"{k:15} {len(r):3} {min(bm):9.4f}..{max(bm):.4f} {min(ch):8.4f}..{max(ch):.4f} {min(ratio):12.3f}..{max(ratio):.3f} {fails:8} {max(x[3] for x in r):18.4f}")
    print(f"all ratios: median {st.median(allratio):.3f}, max {max(allratio):.3f}")
