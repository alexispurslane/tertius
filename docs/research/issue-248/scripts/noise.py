# Per-pixel frame-to-frame noise of the light before the temporal filter: each ceiling pixel's standard deviation over
# the dumped frames over its mean, then the median over the patch; and the share of frames whose light exceeds 2x the mean.
import numpy as np, glob
R = '/tmp/claude-1000/r248'; LUM = np.array([.2126, .7152, .0722])
X0, Y0, X1, Y1 = 440, 53, 840, 160
for name in ['u0', 'u2']:
    fr = sorted(glob.glob(f'{R}/pdump-{name}/renderer-0/frame-*'))
    v = np.stack([np.fromfile(F + '/pixel-light.f32', np.float32).reshape(720, 1280, 4)[Y0:Y1:4, X0:X1:4, :3] @ LUM for F in fr])
    m = v.mean(0)
    rel = v.std(0) / m
    print(f'{name}: frames {len(fr)}  per-pixel relative noise median {np.median(rel):.3f} p90 {np.percentile(rel, 90):.3f}'
          f'  frames above 2x the mean {np.mean(v > 2 * m):.4f}  above 3x {np.mean(v > 3 * m):.4f}')
