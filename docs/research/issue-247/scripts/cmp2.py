# cmp2.py <S> <frames...>: at cmp.py's pixels, the reflection and diffuse light with the kept map (dump) and the settled map
# (dumpe, every face every frame) against the trace.
import sys, numpy as np
exec(open(sys.argv[1] + '/split_lib.py').read())
def comp(root, f):
    r = lambda v: np.fromfile(f'{S}/{root}/{v}/hdr-{f:03d}.bin', np.float32).reshape(H, W, 4)[..., :3] @ LUM
    full, v1, v2 = r('full'), r('view1'), r('view2'); return full - v1 - v2, v1
print('frame | reflection: kept, settled, trace | diffuse: kept, settled, trace')
for f in map(int, sys.argv[2:]):
    c = np.load(f'{S}/cmp-{f}.npy'); ys, xs = c[:, 0].astype(int), c[:, 1].astype(int)
    rk, dk = comp('dump', f); re, de = comp('dumpe', f)
    print(f'{f:3d} | {rk[ys, xs].mean():.3f} {re[ys, xs].mean():.3f} {c[:, 3].mean():.3f} | {dk[ys, xs].mean():.3f} {de[ys, xs].mean():.3f} {c[:, 5].mean():.3f}')
