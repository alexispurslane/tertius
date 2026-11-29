"""Research tool code of #47: a CPU replay of the directional light volume's transport from a buffer dump, under four
rules, so that a rule can be judged before it is built.

Rules:
  main  no walls: main's source rule (each bucket sends by its projected area) and clear share (volume_source.comp on
        main), main's sweep, and a reader that blends the across-face taps' outgoing light.
  old   the walls of #47 as built before rule 3-5: a plate shows its light on a link whose path hits its rectangle,
        hidden by the plates nearer the link's end (linkBetween in volume.glsl).
  stop  the fallback's facts: the links' stop test (rectangles of R1b) and no sending from a plate's place; each cell
        sends its buckets' light by main's source rule.
  col   (e): as new, but the crossing must lie inside the plate's cell only in the two axes other than its largest area
        axis (its column); the shares of one link are capped at 1.
  foot  the footprint rule of 2026-11-28: a plate sends by the share of a one-cell square around the path's crossing of
        its plane that its rectangle covers, times its cover; every plate of the link's cells takes part.
  q0    the trial of 2026-11-29 for #59: as col, but a plate's share on a link is its area projected on the link's path
        (the tap vector -offset), max(0, A . p), in place of |A[axis]|.
  q     as q0, and for each direction and end cell (the sweep and the reader), each plate's positive shares over the four
        taps are scaled so that their tap-weighted sum equals main's share max(0, A . step / max|step|).
  new   the line orchestrator's rule of 2026-11-28: a plate sends to a link's end when the path crosses its plane inside
        its cell from behind to front and its own place sees the end; by its area share; the pass share is the smaller of
        the rectangle's pass share and 1 minus the sent share.
Extents: "estimate" (bucketPlate), "r1" (decideExtent of volume_plates.comp), or "r1b": r1 where an edge that lies on
the cell border keeps the estimate.

The light of a bucket is outgoingLight of the final bounce with grayPaintKeeps(light) taken as the light itself; the
rules are compared with the same light. Light that enters the outer grid from outside is 0, as on the GPU.
"""
import sys, math
import numpy as np

CELLS, LEVELS, REACH, DIRS = 14024, 3, 16, 32
REF = np.array([33 / 64] * 3)
PITCH = 1 / 4


def side_of(l): return REACH + (2 if l == LEVELS - 1 else 0)
def first(l): return l * REACH ** 3
def cell_index(l, c): s = side_of(l); return int(c[0] + s * (c[1] + s * c[2]))
def bucket(l, c, side): return (first(l) + cell_index(l, c)) * 6 + side
def within(l, c): s = side_of(l); return all(0 <= int(v) < s for v in c)
def coords(l, i): s = side_of(l); return (i % s, i // s % s, i // (s * s))


def step_of(d):
    o = d // 4; v = np.ones(3, int); m = d % 4
    if m < 3: v[m] = 3
    return v * (1 - 2 * np.array([o & 1, (o >> 1) & 1, o >> 2]))


def major(st):
    m = abs(st); return 0 if m[0] >= max(m[1], m[2]) else (1 if m[1] >= m[2] else 2)


def taps(st):
    m = abs(st); ax = major(st); u, v = (ax + 1) % 3, (ax + 2) % 3
    sh = np.array([m[u], m[v]]) / m[ax]; out = []
    for i in range(4):
        cr = np.array([i % 2, i // 2]); w = (1 - sh) * (1 - cr) + sh * cr; f = w[0] * w[1]
        off = np.zeros(3, int); off[ax] = -np.sign(st[ax]); off[u] = -cr[0] * np.sign(st[u]); off[v] = -cr[1] * np.sign(st[v])
        out.append((f, off))
    return out


STEPS = [step_of(d) for d in range(DIRS)]
TAPS = [taps(s) for s in STEPS]


def expected_scale(an, d):
    """Rule qe: the plate's sent shares along direction d (rule (e)'s |A[axis]| per crossing) times main's share over
    their mean over places in the cell. That mean is sum_i f_i max(0, A . p_i), per tap i of weight f_i and
    path p_i = -offset_i: a tap's lattice lines cross the plane inside the plate's column |n . p_i| / |n[axis]| times per
    place, each by |A[axis]|. It depends only on the area vector an and d."""
    st = STEPS[d].astype(float); main = max(0.0, float(an @ (st / np.max(np.abs(st)))))
    mean = sum(f * max(0.0, float(an @ -off)) for f, off in TAPS[d] if f)
    return main / mean if mean > 0 else 0.0


class Plate:
    __slots__ = ("k", "n", "p", "area", "axis", "ext", "cover", "offset")

    def front(self, x): return float(x @ self.n) >= self.offset


class Volume:
    def __init__(self, name, extents="estimate"):
        self.W = np.fromfile(f"{name}-words.bin", dtype=np.uint32)
        self.F = self.W.view(np.float32)
        meta = open(f"{name}-meta.txt").read().split()
        self.eye = np.array([float(v) for v in meta[0:3]])
        self.lo = np.array([float(v) for v in meta[3:6]]); self.hi = np.array([float(v) for v in meta[6:9]])
        self.SURF, self.FIELD, self.BOUNCE, self.LINKS = (int(meta[i]) // 4 for i in (9, 10, 11, 12))
        self.FILT = self.LINKS - 4 * CELLS * 12
        self.extents = extents
        self.cache = {}
        self.excluded = set()

    def grid(self, l):
        g = self.F[4 * l: 4 * l + 4]; return self.eye + g[:3], float(g[3])

    def world(self, l, c, local): corner, w = self.grid(l); return corner + (np.array(c) + local) * w

    def bucket_plate(self, l, c, side):
        if not within(l, c): return None
        k = bucket(l, c, side); w = self.W[self.SURF + 16 * k: self.SURF + 16 * k + 16].view(np.int32)
        o = w[0:3].astype(float); a = int(w[3])
        if a <= 0 or not o.any(): return None
        P = Plate(); P.k = k; P.n = o / np.linalg.norm(o); P.p = w[12:15] / (256 * a); P.area = o / 4096
        m = abs(P.area); P.axis = 0 if m[0] >= max(m[1], m[2]) else (1 if m[1] >= m[2] else 2)
        u, v = (P.axis + 1) % 3, (P.axis + 2) % 3
        ctr = np.array([P.p[u], P.p[v]]); reach = np.clip(np.minimum(ctr, 1 - ctr), 0, .5)
        ext = np.concatenate([ctr - reach, ctr + reach]); border = np.round(ext)
        P.ext = np.where(abs(ext - border) <= 1 / 256, border, ext); P.cover = min(1, m[P.axis] / max(4 * reach[0] * reach[1], 1e-6))
        P.offset = float(P.p @ P.n)
        return P

    def decide(self, P, others):
        """decideExtent of volume_plates.comp."""
        ext = P.ext.copy(); moved = 0
        for edge in range(4):
            along = edge % 2; w = (P.axis + 1 + along) % 3; across = (P.axis + 2 - along) % 3
            best = ext[edge]; nearest = nearest_meeting = 2.0
            for Q in others:
                if Q.axis != w: continue
                at = P.p.copy()
                at[w] = (Q.offset - Q.n[P.axis] * at[P.axis] - Q.n[across] * at[across]) / Q.n[w]
                dist = abs(at[w] - ext[edge])
                if dist > PITCH: continue
                if dist < nearest:
                    nearest = dist
                    if nearest_meeting > 1: best = at[w]
                if Q.front(P.p) == P.front(Q.p) and dist < nearest_meeting:
                    nearest_meeting = dist; best = at[w]
            if self.extents == "r1b" and ext[edge] in (0.0, 1.0): continue
            if best != ext[edge]: ext[edge] = min(1, max(0, best)); moved += 1
        ext[2:] = np.maximum(ext[2:], ext[:2])
        D = Plate(); D.k, D.n, D.p, D.area, D.axis, D.offset = P.k, P.n, P.p, P.area, P.axis, P.offset
        D.ext = ext; D.cover = P.cover
        if moved:
            size = ext[2:] - ext[:2]; covered = abs(P.area[P.axis]); rect = size[0] * size[1]
            D.cover = 1.0 if rect - covered <= PITCH * max(size) else min(1, covered / max(rect, 1e-6))
        return D, moved

    def plates(self, l, c):
        key = (l, tuple(int(v) for v in c))
        if key in self.cache: return self.cache[key]
        est = [self.bucket_plate(l, c, s) for s in range(6)]
        if self.extents in ("r1", "r1b"):
            out = []
            for s in range(6):
                if est[s] is None: out.append(None); continue
                out.append(self.decide(est[s], [q for i, q in enumerate(est) if q is not None and i != s])[0])
            est = out
        res = [p for p in est if p is not None and p.k not in self.excluded]
        self.cache[key] = res
        return res

    def light(self, k):
        """outgoingLight(k, 1), red only."""
        w = self.W[self.SURF + 16 * k: self.SURF + 16 * k + 16]; a = float(w[3])
        ch = CHANNEL[0]
        src = self.W[self.SURF + 16 * k + 8: self.SURF + 16 * k + 11].view(np.float32)[ch] / a
        col = w[4:8].astype(float); b = self.F[self.BOUNCE + 4 * k + ch]
        return float(src + (col[ch] * b + col[3] * b) / 64 / a)

    def area_normal(self, k): return self.W[self.SURF + 16 * k: self.SURF + 16 * k + 4].view(np.int32)


TESTS = [0]
CHANNEL = [0]
FOUND = []
MANY = []
# Per bucket, over the links computed so far (rules new and col): [crossings in its column from behind, of those its place sees the end, links that keep it]
PLATES = {}


def stopped(P, a, b):
    TESTS[0] += 1
    fa, fb = P.front(a), P.front(b)
    if fa == fb: return 0.0, 0.0
    sa = float(a @ P.n) - P.offset; sb = float(b @ P.n) - P.offset; t = sa / (sa - sb)
    hit = a + t * (b - a); u, v = (P.axis + 1) % 3, (P.axis + 2) % 3
    tol = 1 / 4096
    if hit[u] < P.ext[0] - tol or hit[v] < P.ext[1] - tol or hit[u] > P.ext[2] + tol or hit[v] > P.ext[3] + tol: return 0.0, t
    return P.cover, t


def box(low, high):
    return [np.array((x, y, z)) for x in range(low[0], high[0] + 1) for y in range(low[1], high[1] + 1)
            for z in range(low[2], high[2] + 1)]


class Rules:
    def __init__(self, vol, rule):
        self.v = vol; self.rule = rule; self.links = {}; self.out = {}; self.inc = {}

    def pass_share(self, l, c, frm, to, low, high, exclude):
        """The one 'does this point see that point': the pass share of the straight path, by rectangle hits."""
        toward = away = 0.0
        for q in box(low, high):
            for P in self.v.plates(l, c + q):
                if P.k == exclude: continue
                s, _ = stopped(P, frm - q, to - q)
                if s == 0: continue
                if P.front(to - q): toward += s
                else: away += s
        return 1 - min(1, max(toward, away))

    def link(self, l, c, frm, at, low, high, reader):
        """(pass share, [(share, bucket)]) of the link from frm to at in cell c's coordinates."""
        v = self.v; toward = away = 0.0; hits = []; senders = []
        for q in box(low, high):
            for P in v.plates(l, c + q):
                if P.k == reader: continue
                a, b = frm - q, at - q
                s, t = stopped(P, a, b)
                if s > 0:
                    to = P.front(b)
                    if to: toward += s
                    else: away += s
                    hits.append((t, s, to, P))
                if self.rule == "foot" and P.front(b) and not P.front(a):
                    sa = float(a @ P.n) - P.offset; sb = float(b @ P.n) - P.offset; tt = sa / (sa - sb)
                    hit = a + tt * (b - a); iu, iv = (P.axis + 1) % 3, (P.axis + 2) % 3
                    ou = max(0.0, min(hit[iu] + 0.5, P.ext[2]) - max(hit[iu] - 0.5, P.ext[0]))
                    ov = max(0.0, min(hit[iv] + 0.5, P.ext[3]) - max(hit[iv] - 0.5, P.ext[1]))
                    if ou * ov > 0:
                        place = P.p + P.n / 64 + q
                        sees = self.pass_share(l, c, place, at, np.minimum(q, 0), np.maximum(q, 0), P.k)
                        if sees > 0: senders.append((ou * ov * P.cover * sees, P.k))
                if self.rule in ("new", "col", "q0", "q", "qe") and P.front(b) and not P.front(a):
                    sa = float(a @ P.n) - P.offset; sb = float(b @ P.n) - P.offset; tt = sa / (sa - sb)
                    hit = a + tt * (b - a); inside = (hit >= 0) & (hit <= 1)
                    if self.rule != "new": inside[P.axis] = True
                    if inside.all():
                        place = P.p + P.n / 64 + q
                        sees = self.pass_share(l, c, place, at, np.minimum(q, 0), np.maximum(q, 0), P.k)
                        PLATES.setdefault(P.k, [0, 0, 0])[0] += 1
                        if self.rule in ("q0", "q"):
                            path = -np.round(frm - REF)
                            area = min(1.0, max(0.0, float(P.area @ path)))
                        else:
                            area = min(1, abs(P.area[P.axis]))
                        if sees > 0 and area > 0: senders.append((area * sees, P.k)); PLATES[P.k][1] += 1
        rect = 1 - min(1, max(toward, away))
        if self.rule == "stop":
            return rect, []
        if self.rule == "foot":
            FOUND.append(len(senders))
            total = sum(s for s, _ in senders)
            if total > 1: senders = [(s / total, k) for s, k in senders]
            senders.sort(key=lambda x: -x[0])
            return max(0.0, min(rect, 1 - min(1.0, total))), senders[:3]
        if self.rule in ("new", "col", "q0", "q", "qe"):
            FOUND.append(len(senders))
            sent = sum(s for s, _ in senders)
            if self.rule != "new" and sent > 1: senders = [(x / sent, k) for x, k in senders]; sent = 1.0
            senders.sort(key=lambda x: -x[0])
            if len(senders) > 3: MANY.append((l, tuple(c), tuple(at), senders, rect, tuple(frm)))
            kept = senders[:3]
            if self.rule != "new" and kept:
                # The store of 2026-11-29: the kept plates take the dropped plates' share in proportion.
                k3 = sum(x for x, _ in kept); kept = [(x * sent / k3, k) for x, k in kept]
            for _, k in kept: PLATES.setdefault(k, [0, 0, 0])[2] += 1
            return max(0.0, min(rect, 1 - sent)), kept
        hits.sort(key=lambda h: -h[0]); through = group = 1.0; shows = []
        for i, (t, s, to, P) in enumerate(hits):
            if i > 0 and t != hits[i - 1][0]: through = group
            if to: shows.append((s * through, P.k))
            group *= 1 - s
        shows.sort(key=lambda x: -x[0])
        return rect, shows[:3]

    def q_scales(self, d, tap_links):
        """Rule q: for each plate, main's share along direction d over its tap-weighted share in the links of the four taps
        [(weight, link)]."""
        st = STEPS[d].astype(float); weighted = {}
        for f, (passing, shows) in tap_links:
            for s, k in shows:
                if self.v.area_normal(k)[:3].astype(float) @ st <= 0: continue
                weighted[k] = weighted.get(k, 0.0) + f * s
        scales = {}
        for k, wsum in weighted.items():
            main = max(0.0, float(self.v.area_normal(k)[:3].astype(float) / 4096 @ (st / np.max(np.abs(st)))))
            scales[k] = main / wsum if wsum > 0 else 0.0
        return scales

    def link_light(self, lk, d, scales=None):
        passing, shows = lk; st = STEPS[d].astype(float); showing = 0.0; shown = 0.0
        for s, k in shows:
            if self.v.area_normal(k)[:3].astype(float) @ st <= 0: continue
            if scales is not None: s *= scales.get(k, 0.0)
            if self.rule == "qe": s *= expected_scale(self.v.area_normal(k)[:3].astype(float), d)
            showing += s; shown += s * self.v.light(k)
        sc = 1 / max(1, showing)
        return shown * sc, passing, max(0.0, 1 - passing - showing * sc)

    def neighbor(self, l, c, off):
        key = (l, tuple(c), tuple(off))
        if key not in self.links:
            occupied = any(self.v.plates(l, c + q) for q in box(np.minimum(off, 0), np.maximum(off, 0)))
            self.links[key] = self.link(l, c, off + REF, REF, np.minimum(off, 0), np.maximum(off, 0), -1) if occupied else (1.0, [])
        return self.links[key]

    def main_transfer(self, l, c, d):
        st = STEPS[d].astype(float); proj = st / max(abs(st)); front = back = 0.0; src = 0.0
        for s in range(6):
            k = bucket(l, c, s); an = self.v.area_normal(k)
            if an[3] == 0: continue
            a = float(an[:3] @ proj) / 4096; back += max(-a, 0)
            if a <= 0: continue
            front += a; src += a * self.v.light(k)
        return src / max(1, front), 1 - min(1, max(front, back))

    def outgoing_at(self, l, q, inside, d):
        if within(l, q): return self.out[l][d][cell_index(l, q)]
        return self.parent(l, q, inside, d)

    def parent(self, l, outside, inside, d):
        if l + 1 == LEVELS: return 0.0
        if self.rule == "main":
            corner, w = self.v.grid(l); cc, cw = self.v.grid(l + 1)
            world = corner + (np.array(outside) + 0.5) * w
            q = np.clip(np.floor((world - cc) / cw).astype(int), 0, side_of(l + 1) - 1)
            return self.out[l + 1][d][cell_index(l + 1, q)]
        a = np.array(outside) + REF; b = np.array(inside) + REF; side = side_of(l); enter = 0.0
        for k in range(3):
            if outside[k] < 0: enter = max(enter, (0 - a[k]) / (b[k] - a[k]))
            elif outside[k] >= side: enter = max(enter, (side - a[k]) / (b[k] - a[k]))
        entry = a + max(0.0, enter - 1e-3) * (b - a)
        corner, w = self.v.grid(l); cc, cw = self.v.grid(l + 1)
        place = (corner + entry * w - cc) / cw
        q = np.clip(np.floor(place).astype(int), 0, side_of(l + 1) - 1); light = 0.0
        for f, off in TAPS[d]:
            if f == 0: continue
            lk = self.link(l + 1, q, off + REF, place - q, np.minimum(off, 0), np.maximum(off, 0), -1)
            shown, passing, _ = self.link_light(lk, d)
            u = q + off
            up = self.out[l + 1][d][cell_index(l + 1, u)] if within(l + 1, u) else 0.0
            light += f * (passing * up + shown)
        return light

    def sweep(self, l):
        s = side_of(l); self.out[l] = np.zeros((DIRS, s ** 3)); self.inc[l] = np.zeros((DIRS, s ** 3))
        for d in range(DIRS):
            st = STEPS[d]; ax = major(st)
            order = sorted(range(s ** 3), key=lambda i: coords(l, i)[ax] * np.sign(st[ax]))
            for i in order:
                c = np.array(coords(l, i)); inc = 0.0; shown = 0.0
                if self.rule == "main":
                    for f, off in TAPS[d]:
                        if f: inc += f * self.outgoing_at(l, c + off, c, d)
                    src, clear = self.main_transfer(l, c, d)
                    self.inc[l][d][i] = inc; self.out[l][d][i] = inc * clear + src
                    continue
                if self.rule == "stop":
                    shown += self.main_transfer(l, c, d)[0]
                tl = [(f, off, self.neighbor(l, c, off)) for f, off in TAPS[d] if f != 0]
                scales = self.q_scales(d, [(f, lk) for f, _, lk in tl]) if self.rule == "q" else None
                for f, off, lk in tl:
                    sh, passing, _ = self.link_light(lk, d, scales)
                    shown += f * sh; inc += f * passing * self.outgoing_at(l, c + off, c, d)
                self.inc[l][d][i] = inc + shown; self.out[l][d][i] = inc + shown

    def lobe(self, l, c, side):
        """The final pass's diffuse lobe (red) of a cell face."""
        c = np.array(c); n = np.zeros(3); n[side // 2] = 1 if side % 2 == 0 else -1
        own = [P for P in self.v.plates(l, c) if P.k == bucket(l, c, side)]
        diffuse = total = 0.0
        for d in range(DIRS):
            st = STEPS[d]; cos = float(-(st / np.linalg.norm(st)) @ n)
            if cos <= 0: continue
            if not own:
                light = self.inc[l][d][cell_index(l, c)]
            elif self.rule == "main":
                lt = tt = 0.0
                for f, off in TAPS[d]:
                    if off[side // 2] == 0 or f == 0: continue
                    lt += f * self.outgoing_at(l, c + off, c, d); tt += f
                light = lt / tt if tt else 0.0
            else:
                P = own[0]; at = P.p + P.n / 64; lt = tt = 0.0
                tl = [(f, off, self.link(l, c, off + REF, at, np.minimum(off, 0), np.maximum(off, 0), P.k))
                      for f, off in TAPS[d] if off[side // 2] != 0 and f != 0]
                scales = self.q_scales(d, [(f, lk) for f, _, lk in tl]) if self.rule == "q" else None
                for f, off, lk in tl:
                    sh, passing, dark = self.link_light(lk, d, scales)
                    lt += f * (passing * self.outgoing_at(l, c + off, c, d) + sh); tt += f * (1 - dark)
                light = lt / tt if tt > 0 else 0.0
            diffuse += cos * light; total += cos
        return diffuse / total

    def place(self, l, c, side):
        own = [P for P in self.v.plates(l, c) if P.k == bucket(l, c, side)]
        local = own[0].p + own[0].n / 64 if own else REF
        return self.v.world(l, c, local), bool(own)
