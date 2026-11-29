"""Replays incidentAtReader of volume_filter.comp for one reader from a buffer dump, and lists each tap's parts."""
import sys, numpy as np
name, level = sys.argv[1], int(sys.argv[2])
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
