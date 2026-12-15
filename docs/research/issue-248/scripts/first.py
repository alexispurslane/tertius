# Means of pt irr's outputs over a patch: all bounces (field 0), the first bounce (field 2), by texture variant.
import numpy as np, sys
R = '/tmp/claude-1000/r248'
for p in ['ceil', 'floor']:
    base = None
    for v in ['dump', 'g1024', 'g4096', 'cone']:
        try:
            o = np.fromfile(f'{R}/{p}-{v}.irr', np.float64).reshape(-1, 16)
        except FileNotFoundError:
            continue
        ok = (o[:, 9:12] != 0).any(1)
        o = o[ok]
        a, f = o[:, 0].mean(), o[:, 2].mean()
        se = o[:, 4].mean() / np.sqrt(len(o))
        if base is None: base = (a, f, o[:, 2])
        print(f'{p:5s} {v:6s} points {len(o)}  all {a:.6g}  first {f:.6g} (per-point se {o[:,4].mean():.3g})  first / dump {f/base[1]:.4f}  paired sd of ratio {np.std(o[:,2]/np.maximum(base[2],1e-9))/np.sqrt(len(o)):.4f}')
