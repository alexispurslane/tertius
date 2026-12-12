# patch.py <S> <f> <x0> <y0> <x1> <y1>: in a box of render pixels, the reflection (rgb mean) of main and the fix, and the trace's at 24 pixels.
import sys, os, subprocess, numpy as np
exec(open(sys.argv[1] + '/split_lib.py').read()); exec(open(sys.argv[1] + '/rays_lib.py').read())
f, x0, y0, x1, y1 = map(int, sys.argv[2:])
def refl(root):
    r = lambda v: np.fromfile(f'{S}/{root}/{v}/hdr-{f:03d}.bin', np.float32).reshape(H, W, 4)[..., :3]
    return r('full') - r('view1') - r('view2')
rm, ru = refl('dump'), refl('dumpU')
_, g = shaded(f); ray = rays(f)
print('main', rm[y0:y1, x0:x1].reshape(-1, 3).mean(0).round(3), 'fix', ru[y0:y1, x0:x1].reshape(-1, 3).mean(0).round(3))
print('fix p99 lum', np.percentile(ru[y0:y1, x0:x1] @ LUM, 99).round(2), 'fix max', (ru[y0:y1, x0:x1] @ LUM).max().round(2))
rng = np.random.default_rng(1); ys = rng.integers(y0, y1, 24); xs = rng.integers(x0, x1, 24)
t = g['dist'][ys, xs]; r = ray[ys, xs]
np.concatenate([r * np.maximum(t - .05, 0)[:, None], r], -1).astype(np.float64).tofile(f'{S}/pt8/ins-p.bin')
subprocess.run([f'{S}/pt8/pt', f'{S}/dump/full', f'{f:03d}', 'spec', f'{S}/pt8/ins-p.bin', f'{S}/pt8/outs-p.bin', '2048'], check=True, env={**os.environ, 'ALPHA': '0.1444', 'F0': '0.04'}, stderr=subprocess.DEVNULL)
o = np.fromfile(f'{S}/pt8/outs-p.bin').reshape(-1, 6)[:, :3]
print('trace', o.mean(0).round(3), 'fix at those pixels', ru[ys, xs].mean(0).round(3), 'main', rm[ys, xs].mean(0).round(3))
