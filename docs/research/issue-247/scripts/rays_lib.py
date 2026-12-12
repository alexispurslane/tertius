def rays(f):
    cam = np.fromfile(f'{S}/dump/full/camera-{f:03d}.bin', np.float32).reshape(-1, 4)
    X, Y = np.meshgrid(np.arange(W) + .5, np.arange(H) + .5)
    M = np.linalg.inv(cam[5:9].astype(float)); q = np.stack([X / W * 2 - 1, Y / H * 2 - 1, np.full_like(X, .5), np.ones_like(X)], -1) @ M
    d = q[..., :3] / q[..., 3:]; d /= np.linalg.norm(d, axis=-1, keepdims=True)
    return np.where(((d @ cam[2, :3]) < 0)[..., None], -d, d)
