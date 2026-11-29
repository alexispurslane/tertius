"""Research tool code of #47: why the overhead panel, the right wall and the dark canopy of the 1:41 cockpit frame are
darker on the branch than on main with the fixed shuttle. From one dump of the branch (rule qe), for each region's
pixels (the cockpit camera's pose, the distance and normal targets), per grid: the receiver's read (volume_receive.glsl:
the place moved 0.45 cell along the normal, trilinear over 8 cells, the lobes weighted by n^2; the level weights left
out) of the diffuse lobes under main's rule and under qe, both replayed on the dump's plates, and of the GPU's own
filtered lobes (qe, a check of the replay). Then, for the cell face that adds most to main - qe, its largest terms by
direction and tap, and upstream along that direction, cell by cell, where main and qe part: a link that passes less
than 1 (which plates stop it, and where they lie), or light that qe's links show.
With --deck, the timing deck's cabin-camera (demo-exit after LeaveShip, film frame 60) and its regions instead.
usage: regions3.py [--deck] <dump prefix> [region ...]"""
import sys, os, math
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from replay import *
W, H = 848, 477
EYE = np.array([1.60, 1.15, -9.0]); TARGET = np.array([0, 0.58, -11.55]); FOV = math.pi / 3
REGIONS = {"overhead panel": (770, 65, 120, 130), "right wall": (980, 560, 70, 140), "dark canopy": (1100, 150, 150, 100)}
DECK = "--deck" in sys.argv
if DECK:
    sys.argv.remove("--deck")
    EYE = np.array([0.52, 1.05, -11.85]); TARGET = np.array([-0.10, 0.28, -6.5])
    REGIONS = {"floor in front": (130, 540, 255, 165), "dark right wall": (1060, 190, 200, 230), "lit right wall": (885, 230, 175, 190)}
look = TARGET - EYE; yaw = math.atan2(-look[0], -look[2]); pitch = math.atan2(look[1], math.hypot(look[0], look[2]))
def rot(axis, a):
    c, s = math.cos(a), math.sin(a)
    return np.array([[1, 0, 0], [0, c, -s], [0, s, c]]) if axis == 0 else np.array([[c, 0, s], [0, 1, 0], [-s, 0, c]])
R = rot(1, yaw) @ rot(0, pitch)
def octa(e):
    e = e.copy(); n = np.array([e[0], e[1], 1 - abs(e[0]) - abs(e[1])])
    if n[2] < 0: n[0], n[1] = (1 - abs(e[1])) * math.copysign(1, e[0]), (1 - abs(e[0])) * math.copysign(1, e[1])
    return n / np.linalg.norm(n)

prefix = sys.argv[1]; names = sys.argv[2:] or list(REGIONS)
V = Volume(prefix, "r1b")
dist = np.fromfile(prefix + "-distance.bin", np.float32).reshape(H, W)
nrm = np.fromfile(prefix + "-normals.bin", np.float32).reshape(H, W, 4)
tanY = math.tan(FOV / 2); tanX = tanY * W / H
M, Q = Rules(V, "main"), Rules(V, "qe")
for rules in (M, Q):
    for l in reversed(range(LEVELS)): rules.sweep(l)
lobes = {}
def lobe(rules, l, c, side):
    key = (rules.rule, l, tuple(int(x) for x in c), side)
    if key not in lobes: lobes[key] = rules.lobe(l, c, side)
    return lobes[key]
def gpu(l, c, side):
    i = first(l) + cell_index(l, c); return float(V.F[V.FILT + 4 * (i * 12 + side)])
def world(l, c, local=REF): corner, w = V.grid(l); return EYE + corner + (np.array(c) + local) * w

for name in names:
    x0, y0, w0, h0 = REGIONS[name]; s = W / 1280; pts = []
    for y in range(int(y0 * s), int((y0 + h0) * s), 2):
        for x in range(int(x0 * s), int((x0 + w0) * s), 2):
            if dist[y, x] <= 0: continue
            d = np.array([((x + 0.5) / W * 2 - 1) * tanX, (1 - (y + 0.5) / H * 2) * tanY, -1.0]); d /= np.linalg.norm(d)
            pts.append((R @ d * dist[y, x], octa(nrm[y, x, 2:4])))
    if not pts: print(f"== {name}: no surface pixels"); continue
    rel = np.mean([p for p, _ in pts], axis=0); nm = np.mean([n for _, n in pts], axis=0)
    print(f"== {name}: {len(pts)} pixels (every second), mean place {np.round(rel + EYE, 2)} (cabin frame), mean normal {np.round(nm, 2)}", flush=True)
    worst = {}
    for l in range(LEVELS):
        corner, w = V.grid(l); rm = rq = rg = 0.0; inside = 0
        for p, n in pts:
            q = (p - corner) / w + 0.45 * n; local = q - 0.5; b0 = np.floor(local).astype(int); f = local - b0
            if not all(0 <= b0[k] and b0[k] + 1 < side_of(l) for k in range(3)): continue
            inside += 1
            for dd in np.ndindex(2, 2, 2):
                wt = np.prod([f[k] if dd[k] else 1 - f[k] for k in range(3)]); cc = b0 + np.array(dd)
                if wt == 0: continue
                for a in range(3):
                    side = 2 * a + (1 if n[a] < 0 else 0); g = n[a] ** 2
                    if g == 0: continue
                    vm, vq = lobe(M, l, cc, side), lobe(Q, l, cc, side)
                    rm += wt * g * vm; rq += wt * g * vq; rg += wt * g * gpu(l, cc, side)
                    key = (l, tuple(int(x) for x in cc), side); worst[key] = worst.get(key, 0.0) + wt * g * (vm - vq)
        if inside:
            print(f"  level {l} ({w} m): {inside} pixels inside; read (red): main {rm / inside:.4f}, qe {rq / inside:.4f}, "
                  f"GPU {rg / inside:.4f}; main - qe {(rm - rq) / inside:+.4f}", flush=True)
    for (l, C, side), total in sorted(worst.items(), key=lambda t: -t[1])[:2]:
        C = np.array(C); own = [P for P in V.plates(l, C) if P.k == bucket(l, C, side)]
        print(f"  cell face level {l} {tuple(int(x) for x in C)} side {side} at {np.round(world(l, C), 2)}: weight x (main - qe) {total:.3f}; "
              f"lobes main {lobe(M, l, C, side):.4f}, qe {lobe(Q, l, C, side):.4f}, GPU {gpu(l, C, side):.4f}; own plate: "
              + (f"n {np.round(own[0].n, 2)}, place {np.round(world(l, C, own[0].p), 2)}" if own else "none"), flush=True)
        nvec = np.zeros(3); nvec[side // 2] = 1 if side % 2 == 0 else -1; terms = []
        at = own[0].p + own[0].n / 64 if own else REF
        for d in range(DIRS):
            st = STEPS[d]; cos = float(-(st / np.linalg.norm(st)) @ nvec)
            if cos <= 0: continue
            for f, off in TAPS[d]:
                if f == 0 or (own and off[side // 2] == 0): continue
                u = C + off; om = M.outgoing_at(l, u, C, d); oq = Q.outgoing_at(l, u, C, d)
                if own:
                    lk = Q.link(l, C, off + REF, at, np.minimum(off, 0), np.maximum(off, 0), own[0].k)
                else:
                    lk = Q.neighbor(l, C, off)
                sh, pq, dark = Q.link_light(lk, d)
                terms.append((cos * f * (om - (pq * oq + sh)), d, tuple(int(x) for x in off), om, oq, pq, sh, dark))
        terms.sort(key=lambda t: -t[0])
        for t in terms[:3]:
            print(f"    dir {t[1]} {tuple(int(x) for x in STEPS[t[1]])} tap {t[2]}: cos x tap x (main - qe) {t[0]:.4f}; tap's outgoing main {t[3]:.4f}, "
                  f"qe {t[4]:.4f}; qe link passes {t[5]:.2f}, shows {t[6]:.4f}, dark {t[7]:.2f}", flush=True)
        _, d, off, *_ = terms[0]; cell = C + np.array(off); step = 0
        while within(l, cell) and step < 24:
            step += 1; i = cell_index(l, cell)
            om, oq = M.out[l][d][i], Q.out[l][d][i]
            parts = []
            for f, o in TAPS[d]:
                if f == 0: continue
                lk = Q.neighbor(l, cell, o); sh, pq, _ = Q.link_light(lk, d)
                parts.append((f, tuple(int(x) for x in o), pq, sh, M.outgoing_at(l, cell + o, cell, d), Q.outgoing_at(l, cell + o, cell, d), lk))
            src, clear = M.main_transfer(l, cell, d)
            pl = "; ".join(f"side {P.k % 6} n {np.round(P.n, 2)} cover {P.cover:.2f} light {V.light(P.k):.3f}" for P in V.plates(l, cell))
            print(f"    step {step}: cell {tuple(int(x) for x in cell)} at {np.round(world(l, cell), 2)}: out main {om:.4f} (clear {clear:.2f}, own {src:.4f}), qe {oq:.4f}; "
                  + ", ".join(f"tap {p[1]} w {p[0]:.2f}: qe passes {p[2]:.2f} shows {p[3]:.4f}, upstream main {p[4]:.4f} qe {p[5]:.4f}" for p in parts)
                  + f"; plates: {pl or 'none'}", flush=True)
            for p in parts:
                if p[2] < 0.99:
                    o = np.array(p[1]); stops = []
                    for qq in box(np.minimum(o, 0), np.maximum(o, 0)):
                        for P in V.plates(l, cell + qq):
                            sv, _ = stopped(P, o + REF - qq, REF - qq)
                            if sv > 0: stops.append(f"cell {tuple(int(x) for x in cell + qq)} side {P.k % 6} n {np.round(P.n, 2)} at {np.round(world(l, cell + qq, P.p), 2)} stops {sv:.2f}")
                    print(f"      tap {p[1]} is stopped by: " + ("; ".join(stops) or "nothing (its share went to shown plates)"), flush=True)
            if abs(om - oq) < 1e-4 and step > 1: print("    main and qe agree here"); break
            top = max(parts, key=lambda p: p[0] * abs(p[4] - (p[2] * p[5] + p[3])))
            cell = cell + np.array(top[1])
        if not within(l, cell): print("    the path leaves the grid")
