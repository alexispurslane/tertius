# blocks.py <S> <samples> <frames...>: blocks of 64 x 64 render pixels whose shadowed ground holds at least 1024 pixels. Per block,
# the mean reflection with the kept map and with the settled map, and the trace's at 32 random shadowed pixels of the block. Prints
# the sums over the blocks of |kept - trace| and |settled - trace|, weighted by the block's shadowed pixels, and the blocks where
# kept and settled differ by more than 20%.
import sys, os, subprocess, numpy as np
exec(open(sys.argv[1] + '/split_lib.py').read())
exec(open(sys.argv[1] + '/rays_lib.py').read())
NS = int(sys.argv[2])
def comp(root, f):
    r = lambda v: np.fromfile(f'{S}/{root}/{v}/hdr-{f:03d}.bin', np.float32).reshape(H, W, 4)[..., :3] @ LUM
    return r('full') - r('view1') - r('view2')
for f in map(int, sys.argv[3:]):
    shade, g = shaded(f); rk, re = comp('dump', f), comp('dumpe', f); ray = rays(f); rng = np.random.default_rng(f + 1)
    blocks, pts = [], []
    for by in range(0, H, 64):
        for bx in range(0, W, 64):
            m = shade[by:by + 64, bx:bx + 64]
            if m.sum() < 1024: continue
            ys, xs = np.nonzero(m); ys, xs = ys + by, xs + bx; k = rng.choice(len(ys), 32, replace=False)
            t = g['dist'][ys[k], xs[k]]; r = ray[ys[k], xs[k]]; pts.append(np.concatenate([r * np.maximum(t - .05, 0)[:, None], r], -1))
            blocks.append((bx, by, m.sum(), rk[ys, xs].mean(), re[ys, xs].mean()))
    a, b = f'{S}/pt8/inb-{f}.bin', f'{S}/pt8/outb-{f}.bin'; np.concatenate(pts).astype(np.float64).tofile(a)
    subprocess.run([f'{S}/pt8/pt', f'{S}/dump/full', f'{f:03d}', 'spec', a, b, str(NS)], check=True, env={**os.environ, 'ALPHA': '0.1444', 'F0': '0.04'}, stderr=subprocess.DEVNULL)
    tr = (np.fromfile(b).reshape(-1, 6)[:, :3] @ LUM).reshape(-1, 32).mean(1)
    B = np.array(blocks); w = B[:, 2] / B[:, 2].sum()
    ek, ee = (w * abs(B[:, 3] - tr)).sum(), (w * abs(B[:, 4] - tr)).sum()
    print(f'{f:3d} blocks {len(B)} mean kept {(w * B[:, 3]).sum():.3f} settled {(w * B[:, 4]).sum():.3f} trace {(w * tr).sum():.3f} | error kept {ek:.3f} settled {ee:.3f}')
    for (bx, by, n, k_, e_), t_ in zip(B, tr):
        if abs(k_ - e_) > 0.2 * max(k_, e_): print(f'     block ({int(bx)},{int(by)}) pixels {int(n)} kept {k_:.3f} settled {e_:.3f} trace {t_:.3f}')
