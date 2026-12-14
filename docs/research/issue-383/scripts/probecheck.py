"""For lattices on a pane, each probe's share of rays that hit within 3 cm, its median hit distance, and the share of
hits whose geometric normal faces along the ray (back faces). usage: probecheck.py pt frame pane n1xn2..."""
import sys, os, subprocess, numpy as np
pt, frame, pane = sys.argv[1], sys.argv[2], int(sys.argv[3])
T = np.fromfile(frame + "/triangles.f32", np.float32).reshape(-1, 27).astype(np.float64)
tris = T[T[:, 24] == pane]
c = tris[:, :9].reshape(-1, 3)
centered = c - c.mean(0)
_, _, vt = np.linalg.svd(centered, full_matrices=False)
e1, e2 = vt[0], vt[1]
a1, a2 = np.abs(centered @ e1).max(), np.abs(centered @ e2).max()
mid = c.mean(0)
rng = np.random.default_rng(1)
dirs = rng.normal(size=(512, 3)); dirs /= np.linalg.norm(dirs, axis=1, keepdims=True)
for spec in sys.argv[4:]:
    n1, n2 = map(int, spec.split("x"))
    cu = -a1 + (np.arange(n1) + 0.5) * 2 * a1 / n1
    cv = -a2 + (np.arange(n2) + 0.5) * 2 * a2 / n2
    rows = []
    for v in cv:
        row = []
        for u in cu:
            q = mid + u * e1 + v * e2
            rays = np.hstack([np.repeat(q[None], len(dirs), 0), dirs])
            rays.tofile("/tmp/claude-1000/pc.in")
            subprocess.run([pt, frame, "hit", "/tmp/claude-1000/pc.in", "/tmp/claude-1000/pc.out", "1"], check=True, stderr=subprocess.DEVNULL)
            h = np.fromfile("/tmp/claude-1000/pc.out", np.float64).reshape(-1, 7)
            t = np.where(h[:, 0] > 0, np.linalg.norm(h[:, 1:4] - q, axis=1), np.inf)
            row.append(f"{(t < 0.03).mean():.2f}")
        rows.append(" ".join(row))
    print(spec, "share of rays hitting within 3 cm, by probe (rows along the second axis):")
    for r_ in rows: print("   ", r_)
