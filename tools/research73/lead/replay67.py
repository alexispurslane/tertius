"""Research tool code of #67: a CPU replay of main's light volume (4163e5a3b) from a buffer dump of the dump hook, so
that the step at a grid snap can be split by cause.

It repeats, from the dumped cell faces (after the capture, the lighting groups, the outgoing pass and the restriction),
the two bounces of LightVolumePass: the source pass (volume_source.comp), the sweep of each grid from the outer one in
(volume_sweep.comp, with parentOutgoing at a grid's border), and the filter (volume_filter.comp). Then the receiver's
read (volume_receive.glsl, the diffuse lobes only) of each pixel. Half floats round as numpy's float16 does.

Every stage takes its inputs as arguments, so that a part of one frame can be swapped for the other frame's:
  faces      the cell faces' area words, color words and first-bounce outgoing light (area x radiance), per level
  grids      the grids' corners (relative to the camera, m) and widths (m)
The replay checks itself against the dump: the field after the last sweep, the bounce light and the filtered lobes."""
import math
import numpy as np

LEVELS, REACH, DIRS = 3, 16, 32
SIDE = [REACH, REACH, REACH + 2]
GUARD = [0, 0, 1]
CELLS = sum(s ** 3 for s in SIDE)
FIRST = [0, REACH ** 3, 2 * REACH ** 3]
TILES = 344
NEUTRAL, RSCALE, MAXH = 0.02, 64.0, 65504.0


def step_of(d):
    octant, major = d // 4, d % 4
    v = np.ones(3, int)
    if major < 3:
        v[major] = 3
    return v * (1 - 2 * np.array([octant & 1, (octant >> 1) & 1, octant >> 2]))


def major_axis(s):
    m = np.abs(s)
    return 0 if m[0] >= max(m[1], m[2]) else 1 if m[1] >= m[2] else 2


def taps(s):
    """sweepTap: the four (weight, offset) pairs of direction step s."""
    m = np.abs(s); a = major_axis(s); u, v = (a + 1) % 3, (a + 2) % 3
    shift = np.array([m[u], m[v]]) / m[a]
    out = []
    for i in range(4):
        corner = np.array([i % 2, i // 2])
        w = np.where(corner == 1, shift, 1 - shift)
        off = np.zeros(3, int); off[a] = -np.sign(s[a]); off[u] = -corner[0] * np.sign(s[u]); off[v] = -corner[1] * np.sign(s[v])
        out.append((float(w[0] * w[1]), off))
    return out


STEPS = [step_of(d) for d in range(DIRS)]
TAPS = [taps(s) for s in STEPS]


def half(x):
    return np.minimum(np.asarray(x, np.float32), MAXH).astype(np.float16).astype(np.float32)


class Dump:
    """One frame's dump: <prefix>-words.bin and <prefix>-meta.txt, plus the targets."""

    def __init__(self, prefix):
        self.prefix = prefix
        W = np.fromfile(f"{prefix}-words.bin", dtype=np.uint32)
        F = W.view(np.float32)
        meta = [int(v) for v in open(f"{prefix}-meta.txt").read().split()[9:]]
        surf, field, bounce, end = (m // 4 for m in meta)
        self.grids = F[0:4 * LEVELS].reshape(LEVELS, 4).astype(np.float64)
        s = W[surf:surf + CELLS * 6 * 12].reshape(CELLS, 6, 12)
        self.area = s[..., 0:4].view(np.int32).astype(np.float64)          # xyz oriented area, w area (1/4096 face)
        self.color = s[..., 4:8].astype(np.float64)                        # paint sums
        self.source = s[..., 8:11].copy().view(np.float32).astype(np.float64)  # area x outgoing radiance, first bounce
        g = F[surf + CELLS * 6 * 12: surf + CELLS * 6 * 12 + TILES * 6 * 8].reshape(TILES, 6, 8)
        self.group_total, self.group_gray = g[..., 0:3].astype(np.float64), g[..., 4:7].astype(np.float64)
        fw = W[field:field + CELLS * DIRS * 4].reshape(-1, 4)
        lo = (fw & 0xFFFF).astype(np.uint16).view(np.float16).astype(np.float32)
        hi = (fw >> 16).astype(np.uint16).view(np.float16).astype(np.float32)
        self.field_in, self.field_out = self._by_level(lo), self._by_level(hi)
        self.bounce = F[bounce:bounce + CELLS * 6 * 4].reshape(CELLS, 6, 4).astype(np.float64)
        filt = end - CELLS * 12 * 4
        self.filtered = F[filt:end].reshape(CELLS, 12, 4).astype(np.float64)

    @staticmethod
    def _by_level(flat):
        """field index → per level arrays [direction, z, y, x, 4]."""
        out = []
        for l in range(LEVELS):
            n = SIDE[l] ** 3
            block = flat[DIRS * FIRST[l]: DIRS * FIRST[l] + DIRS * n]
            out.append(block.reshape(DIRS, SIDE[l], SIDE[l], SIDE[l], 4).astype(np.float64))
        return out

    def level_faces(self, arr, l):
        """A per-cell array [CELLS, ...] → the level's [z, y, x, ...]."""
        n = SIDE[l] ** 3
        return arr[FIRST[l]:FIRST[l] + n].reshape(SIDE[l], SIDE[l], SIDE[l], *arr.shape[1:])


def color_split(c):
    gray = c.min(axis=-1, keepdims=True)
    return c - gray, gray[..., 0]


def restraint_weight(colored, gray):
    peak = colored.max(axis=-1) + gray
    sat = np.where(peak > 0, colored.max(axis=-1) / np.where(peak > 0, peak, 1), 0)
    return NEUTRAL + (1 - NEUTRAL) * np.minimum(1.0, (sat / 0.78) ** 3)


def gray_paint_keeps(light):
    colored, gray = color_split(light)
    return restraint_weight(colored, gray)[..., None] * colored + NEUTRAL * gray[..., None]


def reflected(color, light, gray_kept):
    return (color[..., 0:3] * light + color[..., 3:4] * gray_kept) / RSCALE


def transfer(area, color, source, bounce, bounce_number):
    """volume_source.comp for every cell and direction: [dir, z, y, x, 4] per level (rgb source, a clear share)."""
    out = []
    for l in range(LEVELS):
        n = SIDE[l]
        A = area[l]  # [z,y,x,6,4]
        rad = np.zeros(A.shape[:-1] + (3,))
        has = A[..., 3] > 0
        w = np.where(has, A[..., 3], 1)[..., None]
        rad = np.where(has[..., None], source[l] / w, 0)
        if bounce_number:
            rad = rad + np.where(has[..., None], reflected(color[l], bounce[l][..., 0:3], gray_paint_keeps(bounce[l][..., 0:3])) / w, 0)
        T = np.zeros((DIRS, n, n, n, 4))
        for d in range(DIRS):
            s = STEPS[d].astype(float); proj = s / np.abs(s).max()
            a = (A[..., 0:3] @ proj) / 4096.0  # [z,y,x,6]
            a = np.where(A[..., 3] != 0, a, 0)
            back = np.maximum(-a, 0).sum(-1)
            pos = np.where(a > 0, a, 0)
            front = pos.sum(-1)
            src = (pos[..., None] * rad).sum(-2)
            T[d, ..., 0:3] = src / np.maximum(1.0, front)[..., None]
            T[d, ..., 3] = 1.0 - np.minimum(1.0, np.maximum(front, back))
        out.append(T)
    return out


def parent_outgoing(grids, l, cells_xyz, field_out_parent, d):
    """parentOutgoing for an array of cell coordinates (..., 3) in xyz order of level l."""
    if l + 1 == LEVELS:
        r = np.zeros(cells_xyz.shape[:-1] + (4,)); r[..., 3] = 1; return r
    g, big = grids[l], grids[l + 1]
    world = g[0:3] + (cells_xyz + 0.5) * g[3]
    coarse = np.clip(np.floor((world - big[0:3]) / big[3]).astype(int), 0, SIDE[l + 1] - 1)
    return field_out_parent[d, coarse[..., 2], coarse[..., 1], coarse[..., 0]]


def sweep(grids, T, border=None):
    """volume_sweep.comp for all levels, outer first. Returns per level (incoming, outgoing), both rounded to half floats
    as stored. `border`, if given, is a function (l, d, cells_xyz, default) → the light that enters at the grid's border."""
    fin, fout = [None] * LEVELS, [None] * LEVELS
    for l in range(LEVELS - 1, -1, -1):
        n = SIDE[l]
        inc_all = np.zeros((DIRS, n, n, n, 4)); out_all = np.zeros((DIRS, n, n, n, 4))
        for d in range(DIRS):
            s = STEPS[d]; a = major_axis(s); u, v = (a + 1) % 3, (a + 2) % 3
            prev = None
            for sl in range(n):
                ca = sl if s[a] > 0 else n - 1 - sl
                xu, xv = np.meshgrid(np.arange(n), np.arange(n), indexing="ij")  # [u-index, v-index]
                inc = np.zeros((n, n, 4))
                for frac, off in TAPS[d]:
                    if frac == 0:
                        continue
                    cu, cv, cpa = xu + off[u], xv + off[v], ca + off[a]
                    inside = (cu >= 0) & (cu < n) & (cv >= 0) & (cv < n) & (0 <= cpa < n)
                    up = np.zeros((n, n, 4))
                    if prev is not None:
                        up[inside] = prev[np.clip(cu, 0, n - 1), np.clip(cv, 0, n - 1)][inside]
                    if not inside.all():
                        c = np.zeros((n, n, 3), int); c[..., a] = cpa; c[..., u] = cu; c[..., v] = cv
                        po = parent_outgoing(grids, l, c, fout[l + 1] if l + 1 < LEVELS else None, d)
                        if border is not None:
                            po = border(l, d, c, po)
                        up[~inside] = po[~inside]
                    inc += frac * up
                idx = [None, None, None]; idx[a] = ca
                # the cell array is [z, y, x]: axis 0 is x → index 2
                sel = [slice(None)] * 3; sel[2 - a] = ca
                Tsl = T[l][d][tuple(sel)]  # remaining two axes in [z,y,x] order minus a
                Tuv = _to_uv(Tsl, a, u, v)
                out = np.minimum(inc * Tuv[..., 3:4] + np.concatenate([Tuv[..., 0:3], np.zeros((n, n, 1))], -1), MAXH)
                prev = out
                inc_all[d][tuple(sel)] = _from_uv(half(inc), a, u, v)
                out_all[d][tuple(sel)] = _from_uv(half(out), a, u, v)
        fin[l], fout[l] = inc_all, out_all
    return fin, fout


def _to_uv(sl, a, u, v):
    """A slice of a [z,y,x] array with axis a fixed → an array indexed [u, v]."""
    rest = [ax for ax in (2, 1, 0) if ax != a]  # world axes of the slice's two remaining array dims, in array order
    # array dims of the slice correspond to world axes in order z,y,x minus a → as listed by `order`
    order = [ax for ax in (2, 1, 0) if ax != a]
    return np.moveaxis(sl, [order.index(u), order.index(v)], [0, 1])


def _from_uv(x, a, u, v):
    order = [ax for ax in (2, 1, 0) if ax != a]
    return np.moveaxis(x, [0, 1], [order.index(u), order.index(v)])


def axis_normal(side):
    n = np.zeros(3); n[side // 2] = 1.0 if side % 2 == 0 else -1.0; return n


def filt(grids, area, fin, fout, final, border=None):
    """volume_filter.comp: per level [z,y,x,6,4] diffuse (and, final, specular) lobes, or the bounce light."""
    diffuse_all, spec_all = [], []
    for l in range(LEVELS):
        n = SIDE[l]
        A = area[l]
        surface = A[..., 3] != 0  # [z,y,x,6]
        z, y, x = np.meshgrid(np.arange(n), np.arange(n), np.arange(n), indexing="ij")
        cxyz = np.stack([x, y, z], -1)
        diff = np.zeros((n, n, n, 6, 4)); spec = np.zeros((n, n, n, 6, 4)); tot = np.zeros((n, n, n, 6, 2))
        for side in range(6):
            if final:
                nrm = np.broadcast_to(axis_normal(side), (n, n, n, 3))
            else:
                an = A[..., side, 0:3]
                ln = np.linalg.norm(an, axis=-1, keepdims=True)
                nrm = np.where(ln > 0, an / np.where(ln > 0, ln, 1), axis_normal(side))
            fa = side // 2
            for d in range(DIRS):
                s = STEPS[d].astype(float); sn = s / np.linalg.norm(s)
                cos = -(nrm @ sn)
                ok = cos > 0
                if not ok.any():
                    continue
                # incidentAcrossFace
                light = np.zeros((n, n, n, 4)); total = 0.0
                for frac, off in TAPS[d]:
                    if frac == 0 or off[fa] == 0:
                        continue
                    q = cxyz + off
                    inside = np.all((q >= 0) & (q < n), -1)
                    val = np.zeros((n, n, n, 4))
                    qc = np.clip(q, 0, n - 1)
                    val[inside] = fout[l][d][qc[..., 2], qc[..., 1], qc[..., 0]][inside]
                    if not inside.all():
                        po = parent_outgoing(grids, l, q, fout[l + 1] if l + 1 < LEVELS else None, d)
                        if border is not None:
                            po = border(l, d, q, po)
                        val[~inside] = po[~inside]
                    light += frac * val; total += frac
                light /= total
                if final:
                    light = np.where(surface[..., side, None], light, fin[l][d])
                w = np.where(ok, cos, 0)
                glossy = w * cos ** 3
                diff[..., side, :] += w[..., None] * light
                spec[..., side, :] += glossy[..., None] * light
                tot[..., side, 0] += w; tot[..., side, 1] += glossy
        diff = diff / tot[..., 0:1]; spec = spec / tot[..., 1:2]
        if not final:
            diff = np.where(surface[..., None], diff, 0)
        diffuse_all.append(diff); spec_all.append(spec)
    return diffuse_all, spec_all


class Frame:
    """A frame's inputs as per-level arrays, ready to replay."""

    def __init__(self, dump):
        self.dump = dump
        self.grids = dump.grids.copy()
        self.area = [dump.level_faces(dump.area, l) for l in range(LEVELS)]
        self.color = [dump.level_faces(dump.color, l) for l in range(LEVELS)]
        self.source = [dump.level_faces(dump.source, l) for l in range(LEVELS)]

    def replay(self, border=None):
        zero = [np.zeros(a.shape[:-1] + (4,)) for a in self.area]
        T0 = transfer(self.area, self.color, self.source, zero, 0)
        fin0, fout0 = sweep(self.grids, T0, border)
        bounce, _ = filt(self.grids, self.area, fin0, fout0, final=False, border=border)
        T1 = transfer(self.area, self.color, self.source, bounce, 1)
        fin1, fout1 = sweep(self.grids, T1, border)
        diffuse, spec = filt(self.grids, self.area, fin1, fout1, final=True, border=border)
        return dict(bounce=bounce, fin=fin1, fout=fout1, diffuse=diffuse, spec=spec)

    def check(self, r):
        """The replay against the dump: the largest relative error of the last field, the bounce light and the lobes."""
        d = self.dump
        out = {}
        for l in range(LEVELS):
            a, b = r["fout"][l], d.field_out[l]
            out[f"field level {l}"] = float(np.abs(a - b).max() / max(1e-9, np.abs(b).max()))
            bb = d.level_faces(d.bounce, l)
            out[f"bounce level {l}"] = float(np.abs(r["bounce"][l] - bb).max() / max(1e-9, np.abs(bb).max()))
            ff = d.level_faces(d.filtered, l)[..., 0:6, :]
            out[f"diffuse level {l}"] = float(np.abs(r["diffuse"][l] - ff).max() / max(1e-9, np.abs(ff).max()))
        return out


def read_pixels(grids, diffuse, p, n, levels=range(LEVELS)):
    """applyLightVolume's diffuse read for points p (N,3) relative to the camera and normals n (N,3): returns per level
    the weight (N,) and the trilinear lobe (N,3), and the blend (N,3)."""
    N = len(p); remaining = np.ones(N); blend = np.zeros((N, 3)); weights, lobes = [], []
    for l in range(LEVELS):
        g = grids[l]; q = (p - g[0:3]) / g[3]
        side = SIDE[l]; centre = np.clip(-g[0:3] / g[3], side / 2 - GUARD[l], side / 2 + GUARD[l])
        lw = np.clip(0.5 * REACH - 0.5 - np.abs(q - centre).max(-1), 0, 1)
        wgt = remaining * lw
        local = np.clip(q + 0.45 * n - 0.5, 0, side - 1); base = np.floor(local).astype(int); f = local - base
        val = np.zeros((N, 3))
        for i in range(8):
            c = np.array([i % 2, i // 2 % 2, i // 4]); ww = np.prod(np.where(c == 1, f, 1 - f), -1)
            cell = np.minimum(base + c, side - 1)
            lobe = np.zeros((N, 3))
            for ax in range(3):
                sd = 2 * ax + (n[:, ax] < 0).astype(int)
                lobe += (n[:, ax] ** 2)[:, None] * diffuse[l][cell[:, 2], cell[:, 1], cell[:, 0], sd, 0:3]
            val += ww[:, None] * lobe
        if l in levels:
            blend += wgt[:, None] * val
        weights.append(wgt); lobes.append(val); remaining = remaining - wgt
    return weights, lobes, blend
