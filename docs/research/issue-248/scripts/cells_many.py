# cells_many.py <patch> <first> <last> <step>: cells.py over many dumped frames (dump3). Per frame: the cosine sum of the
# probes' raw rays (engine) and of the trace's light along the same rays. Env: S, TOOLS.
import sys, os, numpy as np
sys.path.insert(0, os.environ['TOOLS'])
from common import trace
S = os.environ['S']; D = f'{S}/dump3'
LUM = np.array([.2126, .7152, .0722])
P = {'floor': (300, 380, 660, 500), 'back wall': (380, 205, 580, 280), 'ceiling': (330, 40, 630, 120)}
patch = sys.argv[1]; x0, y0, x1, y1 = [round(v * 4 / 3) for v in P[patch]]
frames = range(int(sys.argv[2]), int(sys.argv[3]) + 1, int(sys.argv[4]))

def ea_dir(u, v):
    p = np.stack([u, v], -1) * 2 - 1; a = np.abs(p)
    sd = 1 - (a[..., 0] + a[..., 1]); r = 1 - np.abs(sd)
    phi = np.where(r == 0, 1.0, (a[..., 1] - a[..., 0]) / np.where(r == 0, 1, r) + 1) * (np.pi / 4)
    z = np.where(sd >= 0, 1 - r * r, -(1 - r * r)); s = r * np.sqrt(np.maximum(2 - r * r, 0))
    return np.stack([np.where(p[..., 0] >= 0, 1, -1) * np.cos(phi) * s, np.where(p[..., 1] >= 0, 1, -1) * np.sin(phi) * s, z], -1)

E_list, rays_all, meta = [], [], []
for f in frames:
    rec = np.fromfile(f'{D}/probes-{f:03d}.bin', np.float32).reshape(-1, 8)
    cells = np.fromfile(f'{D}/cells-{f:03d}.bin', np.float32).reshape(-1, 64, 4)
    pts = np.fromfile(f'{D}/points-{f:03d}.bin', np.uint32)
    n = min(len(rec), len(cells)); rec, cells, pts = rec[:n], cells[:n], pts[:n * 64].reshape(n, 64)
    pix = rec[:, 7].view(np.uint32); px, py = pix & 0xffff, pix >> 16
    pos, dist, nrm = rec[:, :3].astype(float), rec[:, 3], rec[:, 4:7].astype(float)
    idx = np.nonzero((dist > 0) & (px >= x0) & (px < x1) & (py >= y0) & (py < y1))[0]
    d = ea_dir((pts[idx] & 0xffff) / 65535.0, (pts[idx] >> 16) / 65535.0)
    cosv = np.einsum('pcj,pj->pc', d, nrm[idx]); up = cosv > 0
    o = np.broadcast_to((pos[idx] + nrm[idx] * 0.002)[:, None, :], d.shape)
    eng = cells[idx, :, :3] @ LUM
    rays_all.append(np.concatenate([o, d], -1)[up]); meta.append((f, len(idx), eng[up], cosv[up], cells[idx, :, 3][up]))
R = np.concatenate(rays_all)
t = trace('orbitcabin', 'rad', R, 'many' + patch.replace(' ', ''), 16).reshape(-1, 5)
k = 0; Ee, Et, Ef_e, Ef_t = [], [], [], []
far_all = []
for f, np_, eng, cosv, ht in meta:
    tt = t[k:k + len(eng)]; k += len(eng)
    far = np.linalg.norm(tt[:, 2:5] - R[k - len(eng):k, :3], axis=-1) > 1e4
    far &= tt[:, 1] > 0
    Ee.append((eng * cosv).sum() / 16 / np_); Et.append((tt[:, 0] * cosv).sum() / 16 / np_)
    Ef_e.append((eng * cosv)[far].sum() / 16 / np_); Ef_t.append((tt[:, 0] * cosv)[far].sum() / 16 / np_)
    far_all.append((eng[far].sum(), tt[far, 0].sum(), far.sum()))
Ee, Et, Ef_e, Ef_t = map(np.array, (Ee, Et, Ef_e, Ef_t))
se = lambda v: v.std(ddof=1) / np.sqrt(len(v))
print(f'{patch}: {len(Ee)} frames, {meta[0][1]} probes in frame {meta[0][0]}')
print('E/pi by the rays, engine %.4f se %.4f | trace along the same rays %.4f se %.4f | ratio %.4f' % (Ee.mean(), se(Ee), Et.mean(), se(Et), Ee.mean() / Et.mean()))
print('  of which planet rays: engine %.4f se %.4f | trace %.4f se %.4f | ratio %.4f' % (Ef_e.mean(), se(Ef_e), Ef_t.mean(), se(Ef_t), Ef_e.mean() / Ef_t.mean()))
fa = np.array(far_all)
print('  planet rays: %d, mean light engine %.2f trace %.2f' % (fa[:, 2].sum(), fa[:, 0].sum() / fa[:, 2].sum(), fa[:, 1].sum() / fa[:, 2].sum()))
print('  other rays: engine %.4f trace %.4f' % ((Ee - Ef_e).mean(), (Et - Ef_t).mean()))
