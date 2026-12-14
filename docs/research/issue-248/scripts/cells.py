# cells.py: the probes' raw rays of frame 23 (cache off, one uniform ray per cell, filter passes 0) against the trace's
# light along the same rays (pt rad: the first surface's albedo times its direct E/pi, plus glow; 0 for a miss).
# Env: S (holds pt8 and dump2), TOOLS (#208's tools).
import sys, os, numpy as np
sys.path.insert(0, os.environ['TOOLS'])
from common import Dump, trace, points
S = os.environ['S']; D = f'{S}/dump2'
LUM = np.array([.2126, .7152, .0722])
rec = np.fromfile(f'{D}/probes-023.bin', np.float32).reshape(-1, 8)
cells = np.fromfile(f'{D}/cells-023.bin', np.float32).reshape(-1, 64, 4)
pts = np.fromfile(f'{D}/points-023.bin', np.uint32)
n = min(len(rec), len(cells))
rec, cells, pts = rec[:n], cells[:n], pts[:n * 64].reshape(n, 64)
pix = rec[:, 7].view(np.uint32); px, py = pix & 0xffff, pix >> 16
pos, dist, nrm = rec[:, :3].astype(float), rec[:, 3], rec[:, 4:7].astype(float)

def ea_dir(u, v):
    p = np.stack([u, v], -1) * 2 - 1; a = np.abs(p)
    sd = 1 - (a[..., 0] + a[..., 1]); r = 1 - np.abs(sd)
    phi = np.where(r == 0, 1.0, (a[..., 1] - a[..., 0]) / np.where(r == 0, 1, r) + 1) * (np.pi / 4)
    z = np.where(sd >= 0, 1 - r * r, -(1 - r * r)); s = r * np.sqrt(np.maximum(2 - r * r, 0))
    return np.stack([np.sign(p[..., 0] + 1e-30) * np.cos(phi) * s, np.sign(p[..., 1] + 1e-30) * np.sin(phi) * s, z], -1)

dirs = ea_dir((pts & 0xffff) / 65535.0, (pts >> 16) / 65535.0)
patch = sys.argv[1] if len(sys.argv) > 1 else 'ceiling'
P = {'floor': (300, 380, 660, 500), 'back wall': (380, 205, 580, 280), 'ceiling': (330, 40, 630, 120)}
x0, y0, x1, y1 = [round(v * 4 / 3) for v in P[patch]]
sel = (dist > 0) & (px >= x0) & (px < x1) & (py >= y0) & (py < y1)
print(patch, 'probes', sel.sum(), 'of', (dist > 0).sum(), 'normal mean', nrm[sel].mean(0).round(3))
idx = np.nonzero(sel)[0]
o = pos[idx][:, None, :] + nrm[idx][:, None, :] * 0.002
d = dirs[idx]
cosv = np.einsum('pcj,pj->pc', d, nrm[idx])
rays = np.concatenate([np.broadcast_to(o, d.shape), d], -1).reshape(-1, 6)
t = trace('orbitcabin', 'rad', rays, 'cells' + patch.replace(' ', ''), 64).reshape(len(idx), 64, 5)
eng = cells[idx, :, :3] @ LUM
hit_t = cells[idx, :, 3]
tr = t[..., 0]
up = cosv > 0
w = np.maximum(cosv, 0)
# E/pi of each probe by the cosine sum over its 64 equal-area cells: (4 pi / 64) / pi = 1/16.
Ee = (eng * w).sum(1) / 16; Et = (tr * w).sum(1) / 16
print('E/pi by the rays: engine %.4f  trace %.4f  ratio %.4f' % (Ee.mean(), Et.mean(), Ee.mean() / Et.mean()))
far_t = np.linalg.norm(t[..., 2:5] - o, axis=-1) > 1e4
hit = t[..., 1] > 0
for name, m in [('trace hit far (planet)', up & hit & far_t), ('trace hit near', up & hit & ~far_t), ('trace miss', up & ~hit)]:
    ce, ct = (eng * w)[m].sum() / 16 / len(idx), (tr * w)[m].sum() / 16 / len(idx)
    print(f'{name}\trays {m.sum()}\tE/pi engine {ce:.4f}\ttrace {ct:.4f}\tratio {ce/max(ct,1e-12):.4f}'
          f'\tengine hit far share {(hit_t[m] > 1e4).mean():.3f}')
# Rays that the trace sends to the planet: the engine's light per ray against the trace's.
m = up & hit & far_t
r = eng[m] / np.maximum(tr[m], 1e-9)
lit = tr[m] > 0.05 * tr[m].max()
print('planet rays, per-ray ratio (lit by the trace): median %.4f p10 %.4f p90 %.4f; engine 0 where the trace is lit: %d of %d'
      % (np.median(r[lit]), np.percentile(r[lit], 10), np.percentile(r[lit], 90), (eng[m][lit] <= 0).sum(), lit.sum()))
print('planet rays, mean light: engine %.4f trace %.4f' % (eng[m].mean(), tr[m].mean()))
np.savez(f'{S}/cells-{patch.replace(" ", "")}.npz', eng=eng, tr=tr, cosv=cosv, hit_t=hit_t, t=t, o=o, d=d)
