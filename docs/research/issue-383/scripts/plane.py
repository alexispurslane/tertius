import sys, numpy as np
f, pane = sys.argv[1], int(sys.argv[2])
T = np.fromfile(f + "/triangles.f32", np.float32).reshape(-1, 27).astype(np.float64)
c = T[T[:, 24] == pane][:, :9].reshape(-1, 3)
_, _, vt = np.linalg.svd(c - c.mean(0))
n = vt[2]
print("[%r,%r,%r]" % tuple(c.mean(0)), "[%r,%r,%r]" % tuple(n))
