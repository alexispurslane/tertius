# raw.py <report> : per scene and line, the largest jump at 1 cm spacing (6 places) whose size exceeds both neighbor
# jumps: excess = |d_i| - max(|d_i-1|, |d_i+1|), relative to the larger light of the pair; and where.
import sys, numpy as np
scene = None; out = {}
for line in open(sys.argv[1]):
    if line.startswith('Scene'): scene = line.split(',')[0]
    if line.startswith('RAW'):
        parts = line.split(); li = int(parts[1]); v = np.array(list(map(float, parts[2:])))
        out[(scene, li)] = v
along = np.linspace(3.5, 5.2, 1024)
for (sc, li), v in sorted(out.items()):
    res = []
    for k in (1, 6):
        u = v[::k]; a = along[::k]
        d = np.diff(u); m = np.maximum(u[:-1], u[1:]); m = np.maximum(m, 0.02 * u.max())
        ex = np.abs(d[1:-1]) - np.maximum(np.abs(d[:-2]), np.abs(d[2:]))
        r = ex / m[1:-1]; i = np.argmax(r)
        res.append(f'spacing {k*1.66:.1f} mm: excess {r[i]:.3f} at {a[i+1]:.3f}..{a[i+2]:.3f}')
    print(sc, li, ' | '.join(res))
