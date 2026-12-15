# stages.py: the ceiling's first bounce at each stage of the probes, by ray plan: the harmonics' irradiance at each
# ceiling probe's own normal (H), this frame's light per pixel before the temporal filter (P), and the history (D), all
# E/pi luma in physical units, means over the dumped frames. Also writes the ceiling probes of def's first frame as pt rays.
import numpy as np, glob, os, sys
R = '/tmp/claude-1000/r248'
LUM = np.array([.2126, .7152, .0722])
X0, Y0, X1, Y1 = 440, 53, 840, 160
def harm_irr(c, n):
    x, y, z = n[:, 0], n[:, 1], n[:, 2]
    Y = np.stack([0.282095 + 0 * x, 0.488603 * y, 0.488603 * z, 0.488603 * x, 1.092548 * x * y, 1.092548 * y * z,
                  0.315392 * (3 * z * z - 1), 1.092548 * x * z, 0.546274 * (x * x - y * y)], 1)
    A = np.array([1] + [2 / 3] * 3 + [0.25] * 5)
    e = np.einsum('pk,pkc->pc', Y * A, c)
    return np.maximum(e, 0)
for name in sys.argv[1:] or ['def', 'uni', 'steer', 'guide']:
    frames = sorted(glob.glob(f'{R}/pdump-{name}/renderer-0/frame-*'))
    if not frames:
        continue
    H, P, D, NP = [], [], [], []
    for k, F in enumerate(frames):
        rec = np.fromfile(F + '/probes.f32', np.float32).reshape(-1, 8)
        pix = rec[:, 7].view(np.uint32); px, py = pix & 0xffff, pix >> 16
        pos, dist, nrm = rec[:, :3], rec[:, 3], rec[:, 4:7]
        ceil = (dist > 0) & (px >= X0) & (px < X1) & (py >= Y0) & (py < Y1) & (nrm[:, 1] < -0.99)
        h = np.fromfile(F + '/harmonics.f32', np.float32).reshape(-1, 28)[:, :27].reshape(-1, 9, 3)
        H.append((harm_irr(h[ceil], nrm[ceil]) @ LUM).mean()); NP.append(ceil.sum())
        W, Hh = 1280, 720
        pl = np.fromfile(F + '/pixel-light.f32', np.float32).reshape(Hh, W, 4)[Y0:Y1, X0:X1, :3]
        pd = np.fromfile(F + '/probe-diffuse.f32', np.float32).reshape(Hh, W, 4)[Y0:Y1, X0:X1, :3]
        P.append((pl @ LUM).mean()); D.append((pd @ LUM).mean())
        if name == 'def' and k == 0:
            d = pos[ceil].astype(np.float64); u = d / np.linalg.norm(d, axis=1, keepdims=True)
            rays = np.concatenate([d - u * 0.05, u], 1); rays.tofile(f'{R}/probes-ceil.rays')
            np.save(f'{R}/probes-ceil-dist.npy', np.c_[np.linalg.norm(d, axis=1), dist[ceil]])
    H, P, D = map(np.array, (H, P, D))
    se = lambda v: v.std(ddof=1) / np.sqrt(len(v))
    print(f'{name:6s} frames {len(frames)} ceiling probes {int(np.mean(NP))}  harmonics at own normal {H.mean():.4f}±{se(H):.4f}'
          f'  pixels before temporal {P.mean():.4f}±{se(P):.4f}  history {D.mean():.4f}±{se(D):.4f}')
