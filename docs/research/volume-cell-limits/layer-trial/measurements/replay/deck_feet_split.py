"""Research tool code of #47's layer-rule trial: the light from above of a floor band of the deck, split by the plate
that sends it, under main's rule or the layer rule (--layer, issue-47-layer-rule 97997790c). It is deck_floor_senders.py
of the opaque-walls record with three changes: the band is an argument (left or right, the floor at a wall's foot), every
direction that moves down counts (not only those whose major axis is y), and the layer rule's sweep keeps in a wall cell
only the taps of the wall's own layer and leaves the wall's own cell faces out of the clear share. The plates' bounce
light is held at the dump's values. usage: deck_feet_split.py [--layer] <left|right> <dump prefix>"""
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
class Opaque(Rules):
    """The fallback trial of #47 (issue-47-opaque-walls, volume_source.comp): main's rule, and clear 0 in a cell where a
    bucket covers at least 0.9 of the cell's cross-section on its own axis, for each direction that crosses its plane."""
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
class Main(Rules):
    def __init__(self, vol): super().__init__(vol, "main")
    def taps(self, l, c, d): return TAPS[d]
class Layer(Rules):
    """The layer rule: a cell where one bucket covers at least 0.9 of the cross-section on its own axis is a wall cell on
    that axis. Its sweep keeps only the taps whose offset on a wall axis is 0, with their weights, and its clear share
    leaves out the buckets of the wall axes. The source is main's."""
    def __init__(self, vol): super().__init__(vol, "main")
    def walls(self, l, c):
        w = set()
        for s in range(6):
            an = self.v.area_normal(bucket(l, c, s))
            if an[3] != 0 and abs(float(an[s // 2])) / 4096 >= 0.9: w.add(s // 2)
        return w
    def taps(self, l, c, d):
        w = self.walls(l, c)
        return [(f, off) for f, off in TAPS[d] if not any(off[a] != 0 for a in w)]
    def main_transfer(self, l, c, d):
        st = STEPS[d].astype(float); proj = st / max(abs(st)); front = back = cf = cb = 0.0; src = 0.0
        w = self.walls(l, c)
        for s in range(6):
            k = bucket(l, c, s); an = self.v.area_normal(k)
            if an[3] == 0: continue
            a = float(an[:3] @ proj) / 4096; back += max(-a, 0)
            if s // 2 not in w: cb += max(-a, 0)
            if a <= 0: continue
            front += a; src += a * self.v.light(k)
            if s // 2 not in w: cf += a
        return src / max(1, front), 1 - min(1, max(cf, cb))
    def sweep(self, l):
        s = side_of(l); self.out[l] = np.zeros((DIRS, s ** 3)); self.inc[l] = np.zeros((DIRS, s ** 3))
        for d in range(DIRS):
            st = STEPS[d]; ax = major(st)
            order = sorted(range(s ** 3), key=lambda i: coords(l, i)[ax] * np.sign(st[ax]))
            for i in order:
                c = np.array(coords(l, i)); inc = 0.0
                for f, off in self.taps(l, c, d):
                    if f: inc += f * self.outgoing_at(l, c + off, c, d)
                src, clear = self.main_transfer(l, c, d)
                self.inc[l][d][i] = inc; self.out[l][d][i] = inc * clear + src
LAYER = "--layer" in sys.argv
if LAYER: sys.argv.remove("--layer")
band, prefix = sys.argv[1], sys.argv[2]
V = Volume(prefix, "r1b"); M = Layer(V) if LAYER else Main(V)
print("rule:", "the layer rule" if LAYER else "main", "; band:", band)
for l in reversed(range(LEVELS)): M.sweep(l)
facts_at = int(open(prefix + "-meta.txt").read().split()[13]) // 4
dist = np.fromfile(prefix + "-distance.bin", np.float32).reshape(H, W)
nrm = np.fromfile(prefix + "-normals.bin", np.float32).reshape(H, W, 4)
tanY = math.tan(FOV / 2); tanX = tanY * W / H
x0, y0, w0, h0 = {"left": (110, 520, 180, 50), "right": (960, 490, 160, 60)}[band]; s = W / 1280; pts = []
for y in range(int(y0 * s), int((y0 + h0) * s), 2):
    for x in range(int(x0 * s), int((x0 + w0) * s), 2):
        if dist[y, x] <= 0: continue
        d = np.array([((x + 0.5) / W * 2 - 1) * tanX, (1 - (y + 0.5) / H * 2) * tanY, -1.0]); d /= np.linalg.norm(d)
        pts.append((R @ d * dist[y, x], octa(nrm[y, x, 2:4])))
L = 1
DOWN = [d for d in range(DIRS) if STEPS[d][1] < 0]
corner, w = V.grid(L); weights = {}; inside = 0
for p, n in pts:
    q = (p - corner) / w + 0.45 * n; local = q - 0.5; b0 = np.floor(local).astype(int); f = local - b0
    if not all(0 <= b0[k] and b0[k] + 1 < side_of(L) for k in range(3)): continue
    inside += 1
    for dd in np.ndindex(2, 2, 2):
        wt = np.prod([f[k] if dd[k] else 1 - f[k] for k in range(3)]); cc = tuple(int(v) for v in b0 + np.array(dd))
        for a in range(3):
            side = 2 * a + (1 if n[a] < 0 else 0); g = n[a] ** 2
            if g and wt: weights[(cc, side)] = weights.get((cc, side), 0.0) + wt * g
weights = {key: v / inside for key, v in weights.items()}
def parent_cell(l, outside):
    corner, w = V.grid(l); cc, cw = V.grid(l + 1)
    world = corner + (np.array(outside) + 0.5) * w
    return tuple(int(v) for v in np.clip(np.floor((world - cc) / cw).astype(int), 0, side_of(l + 1) - 1))
part = {}; read_total = 0.0
CHECK = [0.0]
for d in DOWN:
    st = STEPS[d]; A = [dict() for _ in range(LEVELS)]
    for (cc, side), wt in weights.items():
        C = np.array(cc); nv = np.zeros(3); nv[side // 2] = 1 if side % 2 == 0 else -1
        cosines = [float(-(STEPS[e] / np.linalg.norm(STEPS[e])) @ nv) for e in range(DIRS)]
        total = sum(c for c in cosines if c > 0); cos = cosines[d]
        if cos <= 0: continue
        own = [P for P in V.plates(L, C) if P.k == bucket(L, C, side)]
        taps = [(f, off) for f, off in TAPS[d] if f and (not own or off[side // 2] != 0)]
        tt = sum(f for f, _ in taps) if own else 1.0
        for f, off in taps:
            u = C + off; k = wt * cos / total * f / tt
            if within(L, u): A[L][tuple(int(v) for v in u)] = A[L].get(tuple(int(v) for v in u), 0.0) + k
            else: A[L + 1][parent_cell(L, u)] = A[L + 1].get(parent_cell(L, u), 0.0) + k
    CHECK[0] += sum(v * M.out[l][d][cell_index(l, c)] for l in range(L, LEVELS) for c, v in A[l].items())
    for l in range(L, LEVELS):
        ax = major(st); order = sorted(range(side_of(l) ** 3), key=lambda i: -coords(l, i)[ax] * np.sign(st[ax]))
        proj = st / max(abs(st))
        for i in order:
            c = coords(l, i); a_c = A[l].get(c, 0.0)
            if a_c == 0.0: continue
            _, clear = M.main_transfer(l, np.array(c), d)
            front = 0.0; parts = []
            for sd in range(6):
                k = bucket(l, np.array(c), sd); an = V.area_normal(k)
                if an[3] == 0: continue
                av = float(an[:3] @ proj) / 4096
                if av > 0: front += av; parts.append((k, av * V.light(k)))
            for k, v in parts:
                c_p = a_c * v / max(1, front); part[(l, k)] = part.get((l, k), 0.0) + c_p; read_total += c_p
            if clear == 0: continue
            for f, off in M.taps(l, np.array(c), d):
                if not f: continue
                u = np.array(c) + off
                if within(l, u): A[l][tuple(int(v) for v in u)] = A[l].get(tuple(int(v) for v in u), 0.0) + a_c * clear * f
                elif l + 1 < LEVELS: A[l + 1][parent_cell(l, u)] = A[l + 1].get(parent_cell(l, u), 0.0) + a_c * clear * f
end = np.mean([p for p, _ in pts], axis=0) + np.array([0, 0.1, 0])  # camera-relative
def path_pass(l, k, place):
    """The pass share of the straight path from `place` to `end` (camera-relative), over the plates of the cells it crosses."""
    share = 1.0; seen = set()
    for t in np.linspace(0, 1, 400):
        x = place + t * (end - place)
        for lv in (L, L + 1):
            cc, cw = V.grid(lv); c = tuple(int(v) for v in np.floor((x - cc) / cw))
            if within(lv, c): break
        else: continue
        if (lv, c) in seen: continue
        seen.add((lv, c))
        a, b = (place - cc) / cw - np.array(c), (end - cc) / cw - np.array(c)
        for P in V.plates(lv, np.array(c)):
            if P.k == k or (lv, P.k) == (l, k): continue
            sv, _ = stopped(P, a, b)
            share *= 1 - sv
    return share
print(f"check: the forward read of the initial weights {CHECK[0]:.5f}")
print(f"floor at the {band} wall's foot, 0.5 m grid, {inside} pixels; read from above (every direction moving down): {read_total:.5f} (red)")
rows = sorted(part.items(), key=lambda t: -t[1])
real = false = sent_open = 0.0; PARTS = []
for (l, k), v in rows:
    c = coords(l, k // 6 - first(l)); P = [q for q in V.plates(l, np.array(c)) if q.k == k]
    if not P: continue
    P = P[0]; place = V.world(l, np.array(c), P.p + P.n / 64)
    f = int(V.W[facts_at + first(l) + cell_index(l, c)]); sent = bool(f >> (6 + k % 6) & 1)
    ps = path_pass(l, k, place)
    if not sent and ps > 0.5: real += v
    elif ps <= 0.5: false += v
    else: sent_open += v
    PARTS.append(((l, k), v, sent, ps))
    if v >= 0.01 * read_total:
        print(f"  {100 * v / read_total:5.1f}% level {l} cell {c} side {k % 6}: place {np.round(place + EYE, 2)} n {np.round(P.n, 2)} light {V.light(k):.3f}; "
              f"sent by a stored link {sent}; path to the floor passes {ps:.2f}")
print(f"of main's read from above: lit plates that no stored link sends, path open (#59) {100 * real / read_total:.0f}%; "
      f"path crosses a surface (pass <= 0.5) {100 * false / read_total:.0f}%; sent by a stored link, path open {100 * sent_open / read_total:.0f}%")
import json
json.dump({"read": read_total, "parts": [[l, k, v, sent, ps] for (l, k), v, sent, ps in PARTS]}, open(os.path.join(os.path.dirname(os.path.abspath(__file__)), f"{band}-" + ("layer" if LAYER else "main") + ".json"), "w"))
