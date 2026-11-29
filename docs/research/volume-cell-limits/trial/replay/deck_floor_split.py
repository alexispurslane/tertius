"""Research tool code of #47: where main's extra light on the timing deck's floor in front comes from, by the direction it
travels. For every cell face that the floor region's pixels read (as regions3.py --deck, every second pixel), each
direction's term cos x tap weight x (main - qe) of its lobe, summed with the pixels' read weights, split into:
  from above   : the direction's major axis is y and it moves down,
  from the door: the major axis is z and it moves toward -z (from the hangar, which lies at +z of the camera),
  other.
Also main's own total by the same split. usage: deck_floor_split.py <dump prefix>"""
import sys, os, math
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from replay import *
W, H = 848, 477
EYE = np.array([0.52, 1.05, -11.85]); TARGET = np.array([-0.10, 0.28, -6.5]); FOV = math.pi / 3
look = TARGET - EYE; yaw = math.atan2(-look[0], -look[2]); pitch = math.atan2(look[1], math.hypot(look[0], look[2]))
def rot(axis, a):
    c, s = math.cos(a), math.sin(a)
    return np.array([[1, 0, 0], [0, c, -s], [0, s, c]]) if axis == 0 else np.array([[c, 0, s], [0, 1, 0], [-s, 0, c]])
R = rot(1, yaw) @ rot(0, pitch)
def octa(e):
    e = e.copy(); n = np.array([e[0], e[1], 1 - abs(e[0]) - abs(e[1])])
    if n[2] < 0: n[0], n[1] = (1 - abs(e[1])) * math.copysign(1, e[0]), (1 - abs(e[0])) * math.copysign(1, e[1])
    return n / np.linalg.norm(n)
prefix = sys.argv[1]
class Opaque(Rules):
    """The fallback trial's rule (as in deck_floor_senders.py of this folder)."""
    def __init__(self, vol): super().__init__(vol, "main")
    def main_transfer(self, l, c, d):
        src, clear = super().main_transfer(l, c, d)
        st = STEPS[d].astype(float); unit = st / np.linalg.norm(st)
        for s in range(6):
            an = self.v.area_normal(bucket(l, c, s))
            if an[3] == 0: continue
            n = an[:3].astype(float)
            if abs(n[s // 2]) / 4096 >= 0.9 and abs(unit @ (n / np.linalg.norm(n))) > 0.05: return src, 0.0
        return src, clear
V = Volume(prefix, "r1b"); M, Q = Rules(V, "main"), Opaque(V)
print("columns: main = main's rule; qe = the fallback trial (opaque walls)")
for r in (M, Q):
    for l in reversed(range(LEVELS)): r.sweep(l)
dist = np.fromfile(prefix + "-distance.bin", np.float32).reshape(H, W)
nrm = np.fromfile(prefix + "-normals.bin", np.float32).reshape(H, W, 4)
tanY = math.tan(FOV / 2); tanX = tanY * W / H
x0, y0, w0, h0 = 130, 540, 255, 165; s = W / 1280; pts = []
for y in range(int(y0 * s), int((y0 + h0) * s), 2):
    for x in range(int(x0 * s), int((x0 + w0) * s), 2):
        if dist[y, x] <= 0: continue
        d = np.array([((x + 0.5) / W * 2 - 1) * tanX, (1 - (y + 0.5) / H * 2) * tanY, -1.0]); d /= np.linalg.norm(d)
        pts.append((R @ d * dist[y, x], octa(nrm[y, x, 2:4])))
def kind(st):
    a = major(st)
    return "from above" if a == 1 and st[1] < 0 else "from the door" if a == 2 and st[2] < 0 else "along the floor (major x or z, moving down)" if st[1] < 0 else "other"
def terms(rules, l, C, side):
    """Per direction: cos x (the face's light along it) / sum cos, as Rules.lobe sums it."""
    own = [P for P in V.plates(l, C) if P.k == bucket(l, C, side)]
    n = np.zeros(3); n[side // 2] = 1 if side % 2 == 0 else -1; out = {}; total = 0.0
    for d in range(DIRS):
        st = STEPS[d]; cos = float(-(st / np.linalg.norm(st)) @ n)
        if cos <= 0: continue
        total += cos
        if not own: light = rules.inc[l][d][cell_index(l, C)]
        elif rules.rule == "main":
            lt = tt = 0.0
            for f, off in TAPS[d]:
                if off[side // 2] == 0 or f == 0: continue
                lt += f * rules.outgoing_at(l, C + off, C, d); tt += f
            light = lt / tt if tt else 0.0
        else:
            P = own[0]; at = P.p + P.n / 64; lt = tt = 0.0
            for f, off in TAPS[d]:
                if off[side // 2] == 0 or f == 0: continue
                lk = rules.link(l, C, off + REF, at, np.minimum(off, 0), np.maximum(off, 0), P.k)
                sh, passing, dark = rules.link_light(lk, d)
                lt += f * (passing * rules.outgoing_at(l, C + off, C, d) + sh); tt += f * (1 - dark)
            light = lt / tt if tt > 0 else 0.0
        out[d] = cos * light
    return {d: v / total for d, v in out.items()}
for l in range(LEVELS):
    corner, w = V.grid(l); weights = {}; inside = 0
    for p, n in pts:
        q = (p - corner) / w + 0.45 * n; local = q - 0.5; b0 = np.floor(local).astype(int); f = local - b0
        if not all(0 <= b0[k] and b0[k] + 1 < side_of(l) for k in range(3)): continue
        inside += 1
        for dd in np.ndindex(2, 2, 2):
            wt = np.prod([f[k] if dd[k] else 1 - f[k] for k in range(3)]); cc = tuple(int(v) for v in b0 + np.array(dd))
            for a in range(3):
                side = 2 * a + (1 if n[a] < 0 else 0); g = n[a] ** 2
                if g and wt: weights[(cc, side)] = weights.get((cc, side), 0.0) + wt * g
    if not inside: continue
    split = {"from above": [0.0, 0.0], "from the door": [0.0, 0.0], "along the floor (major x or z, moving down)": [0.0, 0.0], "other": [0.0, 0.0]}
    for (cc, side), wt in weights.items():
        C = np.array(cc); tm, tq = terms(M, l, C, side), terms(Q, l, C, side)
        for d in tm:
            k = kind(STEPS[d]); split[k][0] += wt * tm[d] / inside; split[k][1] += wt * tq[d] / inside
    tot_m = sum(v[0] for v in split.values()); tot_q = sum(v[1] for v in split.values())
    print(f"level {l} ({w} m), {inside} pixels: main {tot_m:.5f}, qe {tot_q:.5f}; " + "; ".join(
        f"{k}: main {v[0]:.5f} ({100 * v[0] / tot_m:.0f}% of main), qe {v[1]:.5f}, main - qe {v[0] - v[1]:+.5f} ({100 * (v[0] - v[1]) / (tot_m - tot_q):.0f}% of the difference)"
        for k, v in split.items()), flush=True)
