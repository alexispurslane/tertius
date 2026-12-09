# mesh.py: the true triangles of a TERTIUS_DIAG_MESH dump, in camera-relative meters, and tests against them.
import numpy as np, struct, os

JOB = np.dtype([("rows", "<f4", (3, 4)), ("vertices", "<u8"), ("indices", "<u8"), ("tris", "<u4"), ("level", "<u4"),
                ("flags", "<u4"), ("material", "<u4")])

class Scene:
    def __init__(self, d):
        g = open(f"{d}/grids.bin", "rb").read()
        self.grids = np.frombuffer(g[:48], dtype="<f4").reshape(3, 4).astype(np.float64)
        self.cells = np.frombuffer(g[48:96], dtype="<i4").reshape(3, 4)
        self.indexAddr, self.vertexAddr = struct.unpack("<QQ", g[96:112])
        # camera-relative = anchor-relative + offset
        self.offset = self.grids[0, :3] - self.cells[0, :3] * self.grids[0, 3]
        _pw = np.fromfile(f"{d}/planes.bin", dtype="<u4"); _nc = _pw.size // 15; self.planes = _pw[: _nc * 12].reshape(-1, 6, 2); self.centers = _pw[_nc * 12:]
        self.fieldPoints = np.fromfile(f"{d}/fieldpoints.bin", dtype="<u4")
        jobs = np.fromfile(f"{d}/jobs.bin", dtype=JOB)
        idx = np.fromfile(f"{d}/index.bin", dtype="<u4")
        ver = np.fromfile(f"{d}/vertex.bin", dtype="<u4")
        seen = set(); tris = []; owner = []
        for j in jobs:
            key = (int(j["vertices"]), int(j["indices"]), j["rows"].tobytes())
            if key in seen:
                continue
            seen.add(key)
            i0 = (int(j["indices"]) - self.indexAddr) // 4
            v0 = (int(j["vertices"]) - self.vertexAddr) // 4
            ii = idx[i0: i0 + 3 * int(j["tris"])].astype(np.int64)
            words = v0 + ii[:, None] * 13 + np.arange(3)[None, :]
            pos = ver[words].view("<f4").astype(np.float64)
            r = j["rows"].astype(np.float64)
            world = pos @ r[:, :3].T + r[:, 3] + self.offset
            tris.append(world.reshape(-1, 3, 3)); owner.append(np.full(int(j["tris"]), len(seen) - 1))
        self.tris = np.concatenate(tris); self.owner = np.concatenate(owner)
        self.jobs = jobs

    def near(self, center, radius):
        t = self.tris
        lo, hi = t.min(1), t.max(1)
        m = np.all(lo <= center + radius, 1) & np.all(hi >= center - radius, 1)
        return t[m], np.nonzero(m)[0]

def segment_hits(tris, a, b, eps=1e-9):
    """The parameters t in [0, 1] where the segment a..b crosses each triangle (nan where it does not)."""
    v0, v1, v2 = tris[:, 0], tris[:, 1], tris[:, 2]
    d = b - a
    e1, e2 = v1 - v0, v2 - v0
    pv = np.cross(d, e2)
    det = np.einsum("ij,ij->i", e1, pv)
    ok = np.abs(det) > eps
    inv = np.where(ok, 1.0 / np.where(ok, det, 1), 0)
    tv = a - v0
    u = np.einsum("ij,ij->i", tv, pv) * inv
    qv = np.cross(tv, e1)
    v = (qv @ d) * inv
    t = np.einsum("ij,ij->i", e2, qv) * inv
    hit = ok & (u >= 0) & (v >= 0) & (u + v <= 1) & (t >= 0) & (t <= 1)
    return np.where(hit, t, np.nan)

def point_tri_dist(p, tris):
    """Distance from p to each triangle (Ericson's closest point)."""
    a, b, c = tris[:, 0], tris[:, 1], tris[:, 2]
    ab, ac, ap = b - a, c - a, p - a
    d1, d2 = np.einsum("ij,ij->i", ab, ap), np.einsum("ij,ij->i", ac, ap)
    bp = p - b; d3, d4 = np.einsum("ij,ij->i", ab, bp), np.einsum("ij,ij->i", ac, bp)
    cp = p - c; d5, d6 = np.einsum("ij,ij->i", ab, cp), np.einsum("ij,ij->i", ac, cp)
    va = d3 * d6 - d5 * d4; vb = d5 * d2 - d1 * d6; vc = d1 * d4 - d3 * d2
    denom = va + vb + vc
    with np.errstate(all="ignore"):
        v = vb / denom; w = vc / denom
        res = a + ab * v[:, None] + ac * w[:, None]
        # regions
        r = res.copy()
        m = (d1 <= 0) & (d2 <= 0); r[m] = a[m]
        m2 = (d3 >= 0) & (d4 <= d3); r[m2] = b[m2]
        m3 = (d6 >= 0) & (d5 <= d6); r[m3] = c[m3]
        vv = d1 / (d1 - d3); m4 = (vc <= 0) & (d1 >= 0) & (d3 <= 0) & ~m & ~m2 & ~m3; r[m4] = (a + ab * vv[:, None])[m4]
        ww = d2 / (d2 - d6); m5 = (vb <= 0) & (d2 >= 0) & (d6 <= 0) & ~m & ~m2 & ~m3 & ~m4; r[m5] = (a + ac * ww[:, None])[m5]
        w6 = (d4 - d3) / ((d4 - d3) + (d5 - d6)); m6 = (va <= 0) & ((d4 - d3) >= 0) & ((d5 - d6) >= 0) & ~m & ~m2 & ~m3 & ~m4 & ~m5
        r[m6] = (b + (c - b) * w6[:, None])[m6]
    return np.linalg.norm(r - p, axis=1)

def plane_normal(x):
    o = np.stack([(x & 0xfff), ((x >> 12) & 0xfff)], -1) / 4095.0 * 2 - 1
    n = np.concatenate([o, (1 - np.abs(o[..., :1]) - np.abs(o[..., 1:]))], -1)
    t = np.maximum(-n[..., 2], 0)
    n[..., 0] += np.where(n[..., 0] >= 0, -t, t); n[..., 1] += np.where(n[..., 1] >= 0, -t, t)
    return n / np.linalg.norm(n, axis=-1, keepdims=True)

def planes_of(scene, globalCell):
    out = []
    for s in range(6):
        x, y = scene.planes[globalCell, s]
        mask = int(y) >> 16
        if mask == 0:
            break
        out.append(dict(n=plane_normal(np.array(x)), offset=(int(y) & 0xffff) / 65535 * 4 - 2, facing=(int(x) >> 24) & 7, mask=mask))
    return out

def nearest(p, tris):
    """The nearest point on the triangles to p, and the index of its triangle."""
    d = point_tri_dist(p, tris)
    k = int(np.argmin(d))
    # recompute the closest point on triangle k by sampling barycentric refinement
    a, b, c = tris[k]
    best, bp = 1e9, a
    for u in np.linspace(0, 1, 41):
        for v in np.linspace(0, 1 - u, max(2, int(41 * (1 - u)))):
            q = a + (b - a) * u + (c - a) * v
            dd = np.linalg.norm(q - p)
            if dd < best: best, bp = dd, q
    return bp, k
