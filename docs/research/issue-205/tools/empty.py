# empty.py <k> [frame]: at the border's places (farPlaces.targets of the dump), the parts of each cone that no line of the
# place's arcs reached (w = 0), and what the sweeps lose by them. For a cone whose lines saw light, the read's whole-cone
# mean is L = sum_p w_p L_p / sum_p w_p, and the sweeps carry the parts by their shares of the cone's solid angle,
# sum_p s_p L_p, with L_p = 0 for an empty part. R = sum_p s_p L_p / L.
import numpy as np, os, sys
S = os.environ['S']; k = int(sys.argv[1]); fr = int(sys.argv[2]) if len(sys.argv) > 2 else 23
P = k * k; MP = 9; SIDE = 18; PF = SIDE * SIDE; CPP = 16; FC = 6 * PF * CPP; LUM = np.array([.2126, .7152, .0722])
w = np.fromfile(f'{S}/p205d/dump/k{k}/places-{fr:03d}.bin', '<u4')
o = 4 + SIDE ** 3 + 6 * PF + FC * MP * 2
tg = w[o:o + FC * MP * 2].view('<f2').astype(float).reshape(6, PF, CPP, MP, 4)[..., :P, :]
vol = np.fromfile(f'{S}/p205d/dump/k{k}/volume-{fr:03d}.bin', '<f4', count=32 * MP * 4, offset=65963904).reshape(32, MP, 4)
def cone_dirs(axis):
    # direction of each of the 16 cones at a place on a face of `axis` (farConeOf inverted)
    out = {}
    for d in range(32):
        octant = d >> 2; below = octant & ((1 << axis) - 1); c = (below | ((octant >> (axis + 1)) << axis)) * 4 + (d & 3)
        if ((octant >> axis) & 1) == 0 or True: out.setdefault(c, []).append(d)
    return out
for face in range(6):
    axis = face // 2; low = face % 2 == 0; cd = cone_dirs(axis)
    # the cones entering the box from this face: the direction's step along the axis leads into the box
    emp = []; R = []; Lw = []
    for c in range(CPP):
        ds = cd[c]
        for d in ds:
            octant = d >> 2; neg = (octant >> axis) & 1  # bit set: the step along the axis is negative (steps())
            if (neg == 0) != low: continue
            s = vol[d, :P, 2]
            t = tg[face, :, c]; wt = t[..., 3]; L = t[..., :3] @ LUM
            tot = wt.sum(1); ok = tot > 0
            if not ok.any(): continue
            Lc = (wt * L).sum(1)[ok] / tot[ok]
            carried = (s[None, :] * np.where(wt > 0, L, 0)).sum(1)[ok] / s.sum()
            emp.append(((wt[ok] == 0) * s[None, :]).sum(1).mean() / s.sum()); R.append(carried.sum() / max(Lc.sum(), 1e-9)); Lw.append(Lc.sum())
    if emp:
        print(f'k={k} face {face}: share of the cones\' solid angle in empty parts {np.mean(emp):.3f} (worst cone {max(emp):.3f}); '
              f'light carried over the lines\' cone mean, weighted by light {np.average(R, weights=Lw):.3f}')
