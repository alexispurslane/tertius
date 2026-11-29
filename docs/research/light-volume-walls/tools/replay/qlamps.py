"""Research tool code of #47 for #59: the trial of rules q0 and q (replay.py) on the lamp stills, beside rule (e) (col).
The middle still: the -z lobes of the 0.5 m cells above each lamp and of their inboard neighbors, and the row y 120 of the
pixel's read in the 0.5 m grid. The near still: the stored light (the pixel's read, levels blended) at the four regions of
tools/lamp_direct.py. Red, in the volume's lobe unit. usage: qlamps.py <lamps folder> rule ..."""
import sys, os, math
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from replay import *
W, H, FOV = 848, 477, math.pi / 3
TARGET = np.array([0, -1.8, -14.5])
folder = sys.argv[1]
def octa(e):
    n = np.array([e[0], e[1], 1 - abs(e[0]) - abs(e[1])])
    if n[2] < 0: n[0], n[1] = (1 - abs(e[1])) * math.copysign(1, e[0]), (1 - abs(e[0])) * math.copysign(1, e[1])
    return n / np.linalg.norm(n)
def rot(axis, a):
    c, s = math.cos(a), math.sin(a)
    return np.array([[1, 0, 0], [0, c, -s], [0, s, c]]) if axis == 0 else np.array([[c, 0, s], [0, 1, 0], [-s, 0, c]])
class Still:
    def __init__(self, n, eye):
        self.pre = f"{folder}/branch/still-{n}"; self.eye = eye; self.v = Volume(self.pre, "r1b")
        self.dist = np.fromfile(self.pre + "-distance.bin", np.float32).reshape(H, W); self.nrm = np.fromfile(self.pre + "-normals.bin", np.float32).reshape(H, W, 4)
        look = TARGET - eye; yaw = math.atan2(-look[0], -look[2]); pitch = math.atan2(look[1], math.hypot(look[0], look[2])); self.R = rot(1, yaw) @ rot(0, pitch)
        self.tanY = math.tan(FOV / 2); self.tanX = self.tanY * W / H
    def point(self, x, y):
        d = np.array([((x + 0.5) / W * 2 - 1) * self.tanX, (1 - (y + 0.5) / H * 2) * self.tanY, -1.0]); d /= np.linalg.norm(d)
        return self.eye + (self.R @ d) * self.dist[y, x], octa(self.nrm[y, x, 2:4])
    def project(self, p):
        q = self.R.T @ (p - self.eye); return ((q[0] / -q[2] / self.tanX + 1) / 2 * W, (1 - q[1] / -q[2] / self.tanY) / 2 * H)
    def read(self, p, n, lobe, levels=None):
        v = self.v; remaining = 1.0; total = 0.0
        for l in range(LEVELS):
            corner, w = v.grid(l); pc = (p - self.eye - corner) / w; side = side_of(l); guard = 1 if l == LEVELS - 1 else 0
            center = np.clip(-corner / w, side / 2 - guard, side / 2 + guard)
            weight = remaining * min(1.0, max(0.0, 0.5 * REACH - 0.5 - float(np.max(np.abs(pc - center)))))
            if levels is not None: weight = 1.0 if l in levels else 0.0
            if weight == 0: continue
            loc = np.clip(pc + 0.45 * n - 0.5, 0, side - 1); b0 = np.floor(loc).astype(int); f = loc - b0; val = 0.0
            for dd in np.ndindex(2, 2, 2):
                wt = np.prod([f[k] if dd[k] else 1 - f[k] for k in range(3)]); cc = tuple(int(x) for x in np.minimum(b0 + np.array(dd), side - 1))
                if wt == 0: continue
                val += wt * sum(n[a] ** 2 * lobe(l, cc, 2 * a + (1 if n[a] < 0 else 0)) for a in range(3) if n[a] != 0)
            total += weight * val; remaining -= weight
            if levels is not None: return total
        return total
def lobes_of(R):
    cache = {}
    def lobe(l, c, side):
        if (l, c, side) not in cache: cache[(l, c, side)] = R.lobe(l, np.array(c), side)
        return cache[(l, c, side)]
    return lobe
for rule in sys.argv[2:]:
    mid = Still(2, np.array([0, -1.6, -18.0])); R = Rules(mid.v, rule)
    for l in (2, 1): R.sweep(l)
    lobe = lobes_of(R)
    cells = {"starboard above (10,9,15)": (10, 9, 15), "its inboard (9,9,15)": (9, 9, 15), "port above (5,9,15)": (5, 9, 15), "its inboard (6,9,15)": (6, 9, 15)}
    print(f"== rule {rule}, middle still, -z lobes (0.5 m): " + "; ".join(f"{k} {lobe(1, c, 5):.4f}" for k, c in cells.items()), flush=True)
    row = []
    for x in range(300, 561, 24):
        if mid.dist[120, x] <= 0: continue
        p, n = mid.point(x, 120); row.append(f"x {p[0]:+.2f}: {mid.read(p, n, lobe, levels=[1]):.4f}")
    print(f"   row y 120 (0.5 m read): " + ", ".join(row), flush=True)
    near = Still(1, np.array([0, -1.8, -16.0])); R = Rules(near.v, rule)
    for l in (2, 1, 0): R.sweep(l)
    lobe = lobes_of(R)
    out = []
    for name, center in (("port inboard", np.array([-0.75, -1.8, -14.7])), ("port above", np.array([-1.35, -1.25, -14.35])),
                         ("starboard inboard", np.array([0.75, -1.8, -14.7])), ("starboard above", np.array([1.35, -1.25, -14.35]))):
        cs = [near.project(center + np.array([dx, dy, 0])) for dx in (-0.15, 0.15) for dy in (-0.15, 0.15)]
        x0, x1 = int(min(c[0] for c in cs)), int(max(c[0] for c in cs)); y0, y1 = int(min(c[1] for c in cs)), int(max(c[1] for c in cs))
        vals = [near.read(*near.point(x, y), lobe) for y in range(max(y0, 0), min(y1 + 1, H), 4) for x in range(max(x0, 0), min(x1 + 1, W), 4) if near.dist[y, x] > 0]
        out.append(f"{name} {np.mean(vals):.4f}")
    print(f"   near still, stored at the regions: " + "; ".join(out), flush=True)
