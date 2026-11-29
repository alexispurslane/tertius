"""Research tool code of #47: the cabin's regions of the 1:41 frame as the pixels read the light volume. From two dumps
(A the nose as it is, B #20's N1), each region pixel's place (the cockpit camera's pose and the distance target) and
geometric normal (the normal target); per grid, the receiver's read of volume_receive.glsl at the place moved 0.45 cell
along the normal (trilinear over 8 cells, the lobes weighted by n^2), with A - B split into the part from cell faces
with surface and the part from those without. The level weights are left out, so each grid's read is shown whole.
usage: cabin2.py A/f60 B/f60"""
import sys, os, math
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from replay import *
W, H = 848, 477
EYE = np.array([1.60, 1.15, -9.0]); TARGET = np.array([0, 0.58, -11.55]); FOV = math.pi / 3
REGIONS = {"left wall": (20, 350, 200, 150), "cabin floor": (700, 600, 200, 80), "console beside the display": (852, 515, 30, 25),
           "overhead panel": (770, 65, 120, 130)}
look = TARGET - EYE; yaw = math.atan2(-look[0], -look[2]); pitch = math.atan2(look[1], math.hypot(look[0], look[2]))
def rot(axis, a):
    c, s = math.cos(a), math.sin(a)
    return np.array([[1, 0, 0], [0, c, -s], [0, s, c]]) if axis == 0 else np.array([[c, 0, s], [0, 1, 0], [-s, 0, c]])
R = rot(1, yaw) @ rot(0, pitch)
def octa(e):
    e = e.copy(); n = np.array([e[0], e[1], 1 - abs(e[0]) - abs(e[1])])
    if n[2] < 0: n[0], n[1] = (1 - abs(e[1])) * math.copysign(1, e[0]), (1 - abs(e[0])) * math.copysign(1, e[1])
    return n / np.linalg.norm(n)
def load(prefix):
    v = Volume(prefix)
    hdr = np.fromfile(prefix + "-hdr.bin", np.float32).reshape(H, W, 4)
    return v, hdr
(A, ha), (B, hb) = load(sys.argv[1]), load(sys.argv[2])
dist = np.fromfile(sys.argv[1] + "-distance.bin", np.float32).reshape(H, W)
nrm = np.fromfile(sys.argv[1] + "-normals.bin", np.float32).reshape(H, W, 4)
tanY = math.tan(FOV / 2); tanX = tanY * W / H
SPEC = "--specular" in sys.argv
def lobes(v, l, c, n):
    i = first(l) + cell_index(l, c); base = v.FILT + 4 * (i * 12 + (6 if SPEC else 0)); total = 0.0; parts = []
    for a in range(3):
        side = 2 * a + (1 if n[a] < 0 else 0); wt = n[a] ** 2
        if wt == 0: continue
        lum = float(v.F[base + 4 * side: base + 4 * side + 3] @ np.array([0.2126, 0.7152, 0.0722]))
        parts.append((wt * lum, v.area_normal(bucket(l, c, side))[3] > 0))
    return parts
for name, (x0, y0, w0, h0) in REGIONS.items():
    s = W / 1280; xs = range(int(x0 * s), int((x0 + w0) * s)); ys = range(int(y0 * s), int((y0 + h0) * s))
    pts = []
    for y in ys:
        for x in xs:
            if dist[y, x] <= 0: continue
            d = np.array([((x + 0.5) / W * 2 - 1) * tanX, (1 - (y + 0.5) / H * 2) * tanY, -1.0]); d /= np.linalg.norm(d)
            g = octa(nrm[y, x, 2:4]); wd = R @ d
            look = wd - 2 * (wd @ g) * g if SPEC else g
            pts.append((x, y, wd * dist[y, x], g, look))
    hd = np.mean([float((ha[y, x, :3] - hb[y, x, :3]) @ np.array([0.2126, 0.7152, 0.0722])) for x, y, *_ in pts])
    hB = np.mean([float(hb[y, x, :3] @ np.array([0.2126, 0.7152, 0.0722])) for x, y, *_ in pts])
    rel = np.mean([t[2] for t in pts], axis=0); nm = np.mean([t[3] for t in pts], axis=0)
    print(f"== {name}: {len(pts)} pixels, mean place {np.round(rel + EYE, 2)} (cabin frame), mean normal {np.round(nm, 2)}; HDR luma A-B {hd:.5f} of B {hB:.5f}")
    for l in (0, 1, 2):
        corner, w = A.grid(l); sp = op = bsum = 0.0; inside = 0
        for x, y, p, n, look in pts:
            q = (p - corner) / w + 0.45 * n; local = q - 0.5; b0 = np.floor(local).astype(int); f = local - b0
            if not all(0 <= b0[k] and b0[k] + 1 < side_of(l) for k in range(3)): continue
            inside += 1
            for dd in np.ndindex(2, 2, 2):
                wt = np.prod([f[k] if dd[k] else 1 - f[k] for k in range(3)]); cc = b0 + np.array(dd)
                if wt == 0: continue
                for (va, sa), (vb, _) in zip(lobes(A, l, cc, look), lobes(B, l, cc, look)):
                    if sa: sp += wt * (va - vb)
                    else: op += wt * (va - vb)
                    bsum += wt * vb
        if inside: print(f"  level {l} ({w} m): {inside} pixels inside; read A-B {(sp + op) / inside:.5f} of B {bsum / inside:.5f}: from faces with surface {sp / inside:.5f}, from faces without {op / inside:.5f}")
