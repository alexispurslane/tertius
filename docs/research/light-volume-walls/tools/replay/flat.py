"""Research tool code of #47: where the light volume holds light that travels toward OutputDitherTests' glowing wall
(z = -4 m, facing +z). For each grid: the wall's plates, and the cells whose filtered +z lobes (diffuse and broad
specular) hold light, by layer along z."""
import sys, os
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from replay import *
v = Volume("flat")
for l in range(LEVELS):
    corner, w = v.grid(l); s = side_of(l)
    plates = {}
    for i in range(s ** 3):
        c = np.array(coords(l, i))
        for side in range(6):
            P = v.bucket_plate(l, c, side)
            if P is not None: plates.setdefault((int(c[2]), side), []).append((P.p[2], P.cover))
    print(f"== level {l}: {w} m cells, corner {np.round(corner, 3)}; plates by layer z and side: " +
          ", ".join(f"z{k[0]} side {k[1]}: {len(x)} plates, local z {np.round(np.mean([a for a, _ in x]), 4)}, cover {np.round(np.mean([b for _, b in x]), 3)}" for k, x in sorted(plates.items())))
    for kind, off in (("diffuse", 0), ("specular", 6)):
        rows = []
        for z in range(s):
            vals = []
            for y in range(s):
                for x in range(s):
                    i = first(l) + cell_index(l, (x, y, z)); o = v.FILT + 4 * (i * 12 + off + 4)
                    vals.append(float(v.F[o + 1]))
            vals = np.array(vals)
            if vals.max() > 0: rows.append(f"z{z} (world {corner[2] + z * w:+.2f}..{corner[2] + (z + 1) * w:+.2f}): max {vals.max():.4g} mean {vals.mean():.4g} nonzero {int((vals > 0).sum())}")
        print(f"  +z {kind} lobes (green) with light: " + ("; ".join(rows) if rows else "none"))
