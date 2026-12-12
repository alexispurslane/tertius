# cmp.py <S> <samples> <frames...>: at 400 shadowed ground pixels of each dumped frame, the renderer's reflection (the full image
# less the probes' diffuse light and the direct light) and its diffuse light against the trace's (pt spec).
import sys, os, subprocess, numpy as np
exec(open(sys.argv[1] + '/split_lib.py').read())
NS = int(sys.argv[2])
def srgb(v): return np.where(v <= .04045, v / 12.92, ((v + .055) / 1.055) ** 2.4)
def rays(f):
    cam = np.fromfile(f'{S}/dump/full/camera-{f:03d}.bin', np.float32).reshape(-1, 4)
    X, Y = np.meshgrid(np.arange(W) + .5, np.arange(H) + .5)
    M = np.linalg.inv(cam[5:9].astype(float)); q = np.stack([X / W * 2 - 1, Y / H * 2 - 1, np.full_like(X, .5), np.ones_like(X)], -1) @ M
    d = q[..., :3] / q[..., 3:]; d /= np.linalg.norm(d, axis=-1, keepdims=True)
    return np.where(((d @ cam[2, :3]) < 0)[..., None], -d, d)
for f in map(int, sys.argv[3:]):
    shade, g = shaded(f)
    ys, xs = np.nonzero(shade); rng = np.random.default_rng(f); pick = rng.choice(len(ys), 400, replace=False); ys, xs = ys[pick], xs[pick]
    r = rays(f)[ys, xs]; t = g['dist'][ys, xs]
    pts = np.concatenate([r * np.maximum(t - .05, 0)[:, None], r], -1)
    a, b = f'{S}/pt8/in-{f}.bin', f'{S}/pt8/out-{f}.bin'; pts.astype(np.float64).tofile(a)
    subprocess.run([f'{S}/pt8/pt', f'{S}/dump/full', f'{f:03d}', 'spec', a, b, str(NS)], check=True, env={**os.environ, 'ALPHA': '0.1444', 'F0': '0.04'}, stderr=subprocess.DEVNULL)
    o = np.fromfile(b).reshape(-1, 6)
    full = rd('full', 'hdr', f, 4)[..., :3] @ LUM; v1 = rd('view1', 'hdr', f, 4)[..., :3] @ LUM; v2 = rd('view2', 'hdr', f, 4)[..., :3] @ LUM
    rest = (full - v1 - v2)[ys, xs]; diff = v1[ys, xs]
    albedo = srgb(rd('full', 'base', f, 4)[..., :3][ys, xs] / 255)
    tspec = o[:, :3] @ LUM; tdiff = (albedo * o[:, 3:]) @ LUM
    print(f'{f:3d} reflection: renderer {rest.mean():.3f} trace {tspec.mean():.3f} ratio {rest.mean() / tspec.mean():.2f} | diffuse: renderer {diff.mean():.3f} trace {tdiff.mean():.3f} ratio {diff.mean() / tdiff.mean():.2f} | median distance {np.median(t):.1f} m')
    np.save(f'{S}/cmp-{f}.npy', np.stack([ys, xs, rest, tspec, diff, tdiff, t], -1))
