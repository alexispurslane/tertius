# The mirror camera's pose from an eye place and a dumped frame's camera axes, with plane P (relative to the eye) and N.
import sys, numpy as np
eye, frame, P, N = np.array(eval(sys.argv[1])), sys.argv[2], np.array(eval(sys.argv[3])), np.array(eval(sys.argv[4]))
C = np.fromfile(f"{frame}/camera.f32", np.float32).reshape(9, 4).astype(np.float64)
r, u, f = (C[i, :3] / np.linalg.norm(C[i, :3]) for i in range(3))
M = np.eye(3) - 2 * np.outer(N, N)
eye_m = eye + 2 * (P @ N) * N
R = np.column_stack([-(M @ r), M @ u, -(M @ f)])
w = np.sqrt(max(0, 1 + R[0, 0] + R[1, 1] + R[2, 2])) / 2
q = np.array([(R[2, 1] - R[1, 2]) / (4 * w), (R[0, 2] - R[2, 0]) / (4 * w), (R[1, 0] - R[0, 1]) / (4 * w), w])
print("forward", f.round(4), "det", round(np.linalg.det(R), 6), "plane distance", round(float(-(P @ N)), 4))
print(",".join(f"{v:.6f}" for v in eye_m) + ";" + ",".join(f"{v:.8f}" for v in q))
