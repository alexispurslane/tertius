# blocks2.py <S> <frames...>: blocks.py's blocks again, with the reflection of the takes without the screen tracer (dumpn), kept and
# settled map, beside the screen tracer's (dump, dumpe). Needs blocks.py's traced values: recomputes them from outb-<f>.bin.
import sys, numpy as np
exec(open(sys.argv[1] + '/split_lib.py').read())
def comp(root, view_root, f):
    r = lambda root_, v: np.fromfile(f'{S}/{root_}/{v}/hdr-{f:03d}.bin', np.float32).reshape(H, W, 4)[..., :3] @ LUM
    return r(root, 'full' if root in ('dump', 'dumpe') else view_root) - r('dump', 'view1') - r('dump', 'view2')
for f in map(int, sys.argv[2:]):
    shade, g = shaded(f); rng = np.random.default_rng(f + 1)
    tr = (np.fromfile(f'{S}/pt8/outb-{f}.bin').reshape(-1, 6)[:, :3] @ LUM).reshape(-1, 32).mean(1)
    a, b = comp('dump', 'full', f), comp('dumpe', 'full', f)
    c = np.fromfile(f'{S}/dumpn/kept/hdr-{f:03d}.bin', np.float32).reshape(H, W, 4)[..., :3] @ LUM
    d = np.fromfile(f'{S}/dumpn/every/hdr-{f:03d}.bin', np.float32).reshape(H, W, 4)[..., :3] @ LUM
    v = lambda name: np.fromfile(f'{S}/dump/{name}/hdr-{f:03d}.bin', np.float32).reshape(H, W, 4)[..., :3] @ LUM
    c, d = c - v('view1') - v('view2'), d - v('view1') - v('view2')
    i = 0; print(f'{f} block: traced | screen tracer kept, settled | map alone kept, settled')
    for by in range(0, H, 64):
        for bx in range(0, W, 64):
            m = shade[by:by + 64, bx:bx + 64]
            if m.sum() < 1024: continue
            ys, xs = np.nonzero(m); ys, xs = ys + by, xs + bx; rng.choice(len(ys), 32, replace=False)
            if by in (256, 320, 640, 704) and bx in (448, 512, 640, 704):
                print(f'  ({bx},{by}): {tr[i]:.3f} | {a[ys, xs].mean():.3f} {b[ys, xs].mean():.3f} | {c[ys, xs].mean():.3f} {d[ys, xs].mean():.3f}')
            i += 1
