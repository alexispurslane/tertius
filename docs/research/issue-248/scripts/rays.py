# rays.py <frame folder> <patch> <step> <out>: camera rays through every <step>th pixel of a patch of the dumped frame
# (1280 x 720), 6 doubles each, for pt. Prints the dump's texture slots.
import sys, numpy as np
F, patch, step, out = sys.argv[1], sys.argv[2], int(sys.argv[3]), sys.argv[4]
P = {'all': (0, 0, 10**9, 10**9), 'ceiling': (440, 53, 840, 160), 'floor': (400, 507, 880, 667)}
cam = np.fromfile(F + '/camera.f32', np.float32).reshape(9, 4)
right, up, fwd, vp = cam[0, :3], cam[1, :3], cam[2, :3], cam[3]
W, H = int(vp[0]), int(vp[1])
x0, y0, x1, y1 = P[patch]; x1, y1 = min(x1, W), min(y1, H)
ys, xs = np.meshgrid(np.arange(y0, y1, step), np.arange(x0, x1, step), indexing='ij')
xs, ys = xs.ravel(), ys.ravel()
dist = np.fromfile(F + '/distance.f32', np.float32).reshape(H, W)
d = fwd[None] + right[None] * (2 * (xs[:, None] + .5) / W - 1) + up[None] * (1 - 2 * (ys[:, None] + .5) / H)
d /= np.linalg.norm(d, axis=1, keepdims=True)
dd = dist[ys, xs].astype(np.float64)[:, None]
r = np.concatenate([d * np.maximum(dd - 0.05, 0), d], 1).astype(np.float64)
r.tofile(out)
np.save(out + '.dist.npy', dist[ys, xs])
print(patch, len(r), 'rays; render', W, H)
print('textures', np.fromfile(F + '/textures.i32', np.int32).reshape(-1, 4).tolist())
