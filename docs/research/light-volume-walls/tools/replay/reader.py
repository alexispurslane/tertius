"""Replays incidentAtReader of volume_filter.comp for one reader from a buffer dump, and lists each tap's parts."""
import sys, numpy as np
name, level, cx, cy, cz, side = sys.argv[1], int(sys.argv[2]), int(sys.argv[3]), int(sys.argv[4]), int(sys.argv[5]), int(sys.argv[6])
d = sys.argv[7] if len(sys.argv) > 7 else None
W = np.fromfile(f"{name}-words.bin", dtype=np.uint32)
meta = open(f"{name}-meta.txt").read().split()
SURF, FIELD, BOUNCE = int(meta[9]) // 4, int(meta[10]) // 4, int(meta[11]) // 4
F = W.view(np.float32)
Reach, Levels = 16, 3
def sideOf(l): return Reach + (2 if l == Levels - 1 else 0)
def first(l): return l * Reach ** 3
def cellIndex(l, c): s = sideOf(l); return c[0] + s * (c[1] + s * c[2])
def bucket(l, c, s): return (first(l) + cellIndex(l, c)) * 6 + s
def within(l, c): return all(0 <= v < sideOf(l) for v in c)
REF = np.array([33 / 64] * 3)
def plate(l, c, s):
    if not within(l, c): return None
    k = bucket(l, c, s); w = W[SURF + 16 * k: SURF + 16 * k + 16].view(np.int32)
    o = w[0:3].astype(float); a = w[3]
    if a <= 0 or not o.any(): return None
    return dict(k=k, n=o / np.linalg.norm(o), p=w[12:15] / (256 * a), area=o / 4096, s=s, c=tuple(c))
def inFront(pl, x): return x @ pl["n"] >= pl["p"] @ pl["n"]
def stopped(pl, a, b):
    if inFront(pl, a) == inFront(pl, b): return 0, 0
    sa = a @ pl["n"] - pl["p"] @ pl["n"]; sb = b @ pl["n"] - pl["p"] @ pl["n"]
    t = sa / (sa - sb); hit = a + t * (b - a); m = abs(pl["area"])
    ax = 0 if m[0] >= max(m[1], m[2]) else (1 if m[1] >= m[2] else 2); u, v = (ax + 1) % 3, (ax + 2) % 3
    ctr = np.array([pl["p"][u], pl["p"][v]]); reach = np.clip(np.minimum(ctr, 1 - ctr), 0, .5)
    if (abs(np.array([hit[u], hit[v]]) - ctr) > reach).any(): return 0, t
    return min(1, m[ax] / max(4 * reach[0] * reach[1], 1e-6)), t
def link(l, c, frm, at, low, high, reader):
    toward = away = 0; hits = []
    for x in range(low[0], high[0] + 1):
        for y in range(low[1], high[1] + 1):
            for z in range(low[2], high[2] + 1):
                q = np.array([x, y, z])
                for s in range(6):
                    pl = plate(l, c + q, s)
                    if pl is None or pl["k"] == reader: continue
                    sh, t = stopped(pl, frm - q, at - q)
                    if sh == 0: continue
                    to = inFront(pl, at - q)
                    if to: toward += sh
                    else: away += sh
                    hits.append((t, sh, to, pl))
    hits.sort(key=lambda h: -h[0])
    through = group = 1; shows = []
    for i, (t, sh, to, pl) in enumerate(hits):
        if i > 0 and t != hits[i - 1][0]: through = group
        if to: shows.append((sh * through, pl))
        group *= 1 - sh
    return 1 - min(1, max(toward, away)), sorted(shows, key=lambda s: -s[0])[:3], hits
def step(dd):
    o = dd // 4; v = np.ones(3, int); mj = dd % 4
    if mj < 3: v[mj] = 3
    return v * (1 - 2 * np.array([o & 1, (o >> 1) & 1, o >> 2]))
def tap(st, i):
    m = abs(st); ax = 0 if m[0] >= max(m[1], m[2]) else (1 if m[1] >= m[2] else 2); u, v = (ax + 1) % 3, (ax + 2) % 3
    sh = np.array([m[u], m[v]]) / m[ax]; cr = np.array([i % 2, i // 2]); w = (1 - sh) * (1 - cr) + sh * cr
    off = np.zeros(3, int); off[ax] = -np.sign(st[ax]); off[u] = -cr[0] * np.sign(st[u]); off[v] = -cr[1] * np.sign(st[v])
    return w[0] * w[1], off
def half_hi(word): return np.array([word >> 16], dtype=np.uint16).view(np.float16)[0]
def outgoing_red(l, c, dd):
    if not within(l, c): return float("nan")
    s = sideOf(l); idx = 32 * first(l) + dd * s ** 3 + cellIndex(l, c)
    return float(half_hi(int(W[FIELD + 4 * idx])))
def plate_red(pl):
    k = pl["k"]; w = W[SURF + 16 * k: SURF + 16 * k + 16]; a = w[3]
    src = W[SURF + 16 * k + 8: SURF + 16 * k + 11].view(np.float32)[0] / a
    col = w[4:8].astype(float); b = F[BOUNCE + 4 * k: BOUNCE + 4 * k + 4]
    return float(src + (col[0] * b[0] + col[3] * b[0]) / 64 / a)
c = np.array([cx, cy, cz]); own = plate(level, c, side); k = own["k"]
at = own["p"] + own["n"] / 64; fa = side // 2
print(f"reader bucket {k}, plate point {own['p'].round(3)}, normal {own['n'].round(3)}, at {at.round(3)}")
for q in [(0, 0, 0)] + [(x, y, z) for x in (-1, 0, 1) for y in (-1, 0, 1) for z in (-1, 0, 1) if (x, y, z) != (0, 0, 0)]:
    for s in range(6):
        pl = plate(level, c + np.array(q), s)
        if pl is not None and q == (0, 0, 0) or (pl is not None and d == "all"):
            print(f"  plate cell+{q} side {s}: point {pl['p'].round(3)} normal {pl['n'].round(2)} area {pl['area'].round(3)} red {plate_red(pl):.4g}")
n = np.zeros(3); n[fa] = 1 if side % 2 == 0 else -1
tot = 0; rows = []
for dd in range(32):
    st = step(dd); cos = -(st / np.linalg.norm(st)) @ n
    if cos <= 0: continue
    light = 0; total = 0
    for i in range(4):
        fr, off = tap(st, i)
        if off[fa] == 0 or fr == 0: continue
        passing, shows, hits = link(level, c, off + REF, at, np.minimum(off, 0), np.maximum(off, 0), k)
        up = outgoing_red(level, c + off, dd)
        stepv = st.astype(float); showing = 0; shown = 0
        for seen, pl in shows:
            if pl["area"] @ stepv <= 0: continue
            showing += seen; shown += seen * plate_red(pl)
        sc = 1 / max(1, showing); dark = max(0, 1 - passing - showing * sc)
        part = fr * (passing * up + shown * sc); light += part; total += fr * (1 - dark)
        rows.append((part, dd, tuple(off), fr, passing, up, [(round(s, 3), p["c"], p["s"], round(plate_red(p), 4)) for s, p in shows]))
    tot += cos * (light / total if total else 0)
rows.sort(key=lambda r: -r[0])
for r in rows[:12]: print("part %.4g dir %d off %s frac %.3f pass %.3f upwind %.4g shows %s" % r)
eye = np.array([float(v) for v in meta[0:3]]); lo = np.array([float(v) for v in meta[3:6]]); hi = np.array([float(v) for v in meta[6:9]])
g = F[4 * level: 4 * level + 4]; corner = eye + g[:3]; cw = g[3]
def world(cc, local): return corner + (np.array(cc) + local) * cw
print(f"grid {level}: cell width {cw}, box {lo} .. {hi}; reader cell ref at {world(c, REF).round(3)}")
for extra in sys.argv[8:]:
    t = np.array([int(v) for v in extra.split(",")]); tc = c + t
    r = world(tc, REF); inside = bool(((r > lo) & (r < hi)).all())
    print(f"tap cell {tuple(tc)} ref {r.round(3)} inside box {inside}")
    for dd in range(32):
        pass
    passing, shows, hits = link(level, c, t + REF, at, np.minimum(t, 0), np.maximum(t, 0), k)
    print(f"  link to reader: pass {passing:.3f}, hits {[(round(h[0],3), round(h[1],3), h[2], h[3]['c'], h[3]['s']) for h in hits]}")
    for q in [(x, y, z) for x in range(min(t[0],0), max(t[0],0)+1) for y in range(min(t[1],0), max(t[1],0)+1) for z in range(min(t[2],0), max(t[2],0)+1)]:
        for s in range(6):
            pl = plate(level, c + np.array(q), s)
            if pl is not None:
                print(f"    plate cell {tuple(c + np.array(q))} side {s}: point {pl['p'].round(3)} world {world(c + np.array(q), pl['p']).round(3)} area {pl['area'].round(3)}")
