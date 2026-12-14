"""Copy a dumped frame with the eye moved back by D m along its forward axis (projected to keep its height): every
place moves forward by D, except the small boxes (under 3 m across) that hold the eye, such as the player's body,
which move with it. usage: shift_dump.py <frame folder> <out folder> <D>"""
import os, shutil, sys
import numpy as np
src, dst, D = sys.argv[1], sys.argv[2], float(sys.argv[3])
shutil.copytree(src, dst, dirs_exist_ok=True)
C = np.fromfile(os.path.join(src, "camera.f32"), np.float32).reshape(9, 4)
fwd = C[2, :3].astype(np.float64).copy(); fwd[1] = 0; fwd /= np.linalg.norm(fwd)
shift = (fwd * D).astype(np.float32)
T = np.fromfile(os.path.join(src, "triangles.f32"), np.float32).reshape(-1, 27)
I = np.fromfile(os.path.join(src, "instances.f32"), np.float32).reshape(-1, 16)
L = np.fromfile(os.path.join(src, "lights.f32"), np.float32).reshape(-1, 32)
keep = set()
for i in range(len(I)):
    c = T[T[:, 24] == i][:, :9].reshape(-1, 3)
    if len(c) and np.all(c.min(0) < 0) and np.all(c.max(0) > 0) and np.linalg.norm(c.max(0) - c.min(0)) < 3:
        keep.add(i)
moves = ~np.isin(T[:, 24].astype(int), list(keep))
for k in range(3):
    T[moves, 3 * k:3 * k + 3] += shift
far = np.abs(I[:, :3]).max(1) > 1e6
for i in range(len(I)):
    if i not in keep and not far[i]:
        I[i, :3] += shift
L[L[:, 3] < 1e12, :3] += shift
T.tofile(os.path.join(dst, "triangles.f32")); I.tofile(os.path.join(dst, "instances.f32")); L.tofile(os.path.join(dst, "lights.f32"))
print("moved by", shift, "kept", sorted(keep))
