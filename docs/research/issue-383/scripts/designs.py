"""Best cases of the two designs of #383 on a dumped frame, against the mirror-image reference, with pt.

usage: designs.py <pt binary> <frame folder> <out folder> <pixel step> <samples> [pane instance]

The reference: each pane pixel's reflected ray, traced from the pane's point (pt leaves glass out, so the pane is gone).
Every variant reads the light along some ray with pt's mode `ray` and weighs it by Schlick's F at the pixel, as the
engine does; the table gives each variant's mean F * L over the pane's pixels against the reference's.

  middle      one probe at the middle of the pane's box (main).
  lattice NxM probes at the middles of an N x M grid of equal parts of the pane, blended bilinearly by the pixel's place.
  march-*     one probe at the middle, and the reflected ray marched from the pixel's point against the probe's distance
              to what it sees in each direction: -exact asks pt for the distance in each direction, -smooth reads the mean
              distance of each of 16 x 16 equal-area cells, 2 x 2 rays each, interpolated across the cells' middles,
              -cell takes the cell's distance as it is (the dropped march of #261). The light is then the probe's light
              toward the found point.
"""
import json, os, struct, subprocess, sys
import numpy as np

pt, frame, out, step, samples = sys.argv[1], sys.argv[2], sys.argv[3], int(sys.argv[4]), int(sys.argv[5])
pane_arg = int(sys.argv[6]) if len(sys.argv) > 6 else None
os.makedirs(out, exist_ok=True)
want = set(os.environ.get("R383_VARIANTS", "lattice,march").split(","))


def f32(name):
    return np.fromfile(os.path.join(frame, name), np.float32)


def run(mode, rays, samples=1):
    rays = np.ascontiguousarray(rays, np.float64)
    src, dst = os.path.join(out, f"in-{mode}.f64"), os.path.join(out, f"out-{mode}.bin")
    rays.tofile(src)
    subprocess.run([pt, frame, mode, src, dst, str(samples)], check=True, stderr=subprocess.DEVNULL)
    if mode == "hit":
        return np.fromfile(dst, np.float64).reshape(-1, 7)
    return np.fromfile(dst, np.float32).reshape(-1, 4)


def hit_distance(origins, dirs):
    """Distance along each ray to its first non-glass surface, inf where it meets nothing."""
    h = run("hit", np.hstack([origins, dirs]))
    t = np.linalg.norm(h[:, 1:4] - origins, axis=1)
    return np.where(h[:, 0] > 0, t, np.inf)


def light(origins, dirs):
    r = run("ray", np.hstack([origins, dirs]), samples)
    return r[:, :3]


def luma(rgb):
    return rgb @ np.array([0.2126, 0.7152, 0.0722])


# --- the eye's pixels ---------------------------------------------------------------------------------------------
C = f32("camera.f32").reshape(9, 4).astype(np.float64)
right, up, forward = C[0, :3], C[1, :3], C[2, :3]
w, h = int(round(1 / C[3, 2])), int(round(1 / C[3, 3]))
ys, xs = np.mgrid[step // 2:h:step, step // 2:w:step]
xs, ys = xs.ravel(), ys.ravel()
nx, ny = (xs + 0.5) / w * 2 - 1, (ys + 0.5) / h * 2 - 1
eye_dirs = forward[None] + right[None] * nx[:, None] - up[None] * ny[:, None]
eye_dirs /= np.linalg.norm(eye_dirs, axis=1, keepdims=True)
T = f32("triangles.f32").reshape(-1, 27).astype(np.float64)
I = f32("instances.f32").reshape(-1, 16)
M = f32("materials.f32").reshape(-1, 16)

# The eye can sit inside a box, such as the player's body, whose inner faces the engine culls and pt does not: start
# each eye ray where it leaves every small (under 3 m across) opaque instance box that holds the eye.
start = np.zeros(len(eye_dirs))
for i in range(len(I)):
    c = T[T[:, 24] == i][:, :9].reshape(-1, 3)
    if len(c) == 0 or int(I[i, 7]) == 1:
        continue
    lo, hi = c.min(0), c.max(0)
    if np.all(lo < 0) and np.all(hi > 0) and np.linalg.norm(hi - lo) < 3:
        with np.errstate(divide="ignore", invalid="ignore"):
            exit_t = np.nanmin(np.where(eye_dirs > 0, hi / eye_dirs, np.where(eye_dirs < 0, lo / eye_dirs, np.inf)), 1)
        print(f"eye inside instance {i}; eye rays start past its box")
        start = np.maximum(start, exit_t + 1e-3)
opaque_t = start + hit_distance(eye_dirs * start[:, None], eye_dirs)

# --- the panes ------------------------------------------------------------------------------------------------------
glass = [i for i in range(len(I)) if int(I[i, 7]) == 1]


def intersect(tris, d):
    """Nearest hit of rays from the origin along d with triangles (n, 9): distance (inf for none) and triangle."""
    best, which = np.full(len(d), np.inf), np.full(len(d), -1)
    for k, tri in enumerate(tris):
        a, b, c = tri[0:3], tri[3:6], tri[6:9]
        e1, e2 = b - a, c - a
        pv = np.cross(d, e2)
        det = pv @ e1
        ok = np.abs(det) > 1e-12
        inv = np.where(ok, 1 / np.where(ok, det, 1), 0)
        tv = -a
        u = (pv @ tv) * inv
        qv = np.cross(tv, e1)
        v = (d @ qv) * inv
        t = (qv @ e2) * inv
        good = ok & (u >= 0) & (v >= 0) & (u + v <= 1) & (t > 1e-6) & (t < best)
        best[good], which[good] = t[good], k
    return best, which


panes = {}
for g in glass:
    tris = T[T[:, 24] == g]
    t, which = intersect(tris, eye_dirs)
    seen = t < opaque_t
    panes[g] = (int(seen.sum()), tris, t, which, seen)
table = sorted(((v[0], g) for g, v in panes.items()), reverse=True)
print("glass instances by pixels seen (step %d):" % step, [(g, n) for n, g in table[:8]])
pane = pane_arg if pane_arg is not None else table[0][1]
count, tris, pane_t, which, seen = panes[pane]
material = M[int(I[pane, 5])]
f0 = 0.16 * float(material[9]) ** 2
print(f"pane instance {pane}: {count} pixels, reflectance {material[9]:.3f}, F0 {f0:.4f}")

d = eye_dirs[seen]
p = d * pane_t[seen][:, None]
tri = tris[which[seen]]
n = np.cross(tri[:, 3:6] - tri[:, 0:3], tri[:, 6:9] - tri[:, 0:3])
n /= np.linalg.norm(n, axis=1, keepdims=True)
n *= -np.sign(np.sum(n * d, axis=1))[:, None]
cos = -np.sum(d * n, axis=1)
r = d + 2 * cos[:, None] * n
F = f0 + (1 - f0) * (1 - np.clip(cos, 0, 1)) ** 5
over_space = ~np.isfinite(opaque_t[seen])

# The pane's box: its middle and in-plane axes from its corners.
corners = tris[:, :9].reshape(-1, 3)
mid = 0.5 * (corners.min(0) + corners.max(0))
centered = corners - corners.mean(0)
_, _, vt = np.linalg.svd(centered, full_matrices=False)
e1, e2, e3 = vt[0], vt[1], vt[2]
a1, a2 = np.abs(centered @ e1).max(), np.abs(centered @ e2).max()
mid = corners.mean(0)
print(f"pane middle {mid.round(3)}, half extents {a1:.3f} x {a2:.3f} m, eye distance to plane {abs(mid @ e3):.3f} m")

results = {}
ref = light(p + r * 1e-4, r)
results["reference"] = ref


def report(name, L):
    results[name] = L
    rows = []
    for region, mask in (("pane", np.ones(len(L), bool)), ("over space", over_space)):
        if mask.sum() == 0:
            continue
        a = luma(F[mask, None] * L[mask]).mean()
        b = luma(F[mask, None] * ref[mask]).mean()
        rows.append(f"{region} {a:.4f} / {b:.4f} = {a / b:.3f}")
    print(f"  {name:16s} " + "   ".join(rows), flush=True)


# --- design A: probes on a lattice across the pane ------------------------------------------------------------------
report("middle", light(np.repeat(mid[None], len(p), 0), r))
u_p, v_p = (p - mid) @ e1, (p - mid) @ e2


def neighbours(x, centres):
    """The two probes on each side of x along one axis, and the weight of the second."""
    if len(centres) == 1:
        return np.zeros(len(x), int), np.zeros(len(x), int), np.zeros(len(x))
    f = np.clip((x - centres[0]) / (centres[1] - centres[0]), 0, len(centres) - 1 - 1e-9)
    i0 = np.floor(f).astype(int)
    return i0, np.minimum(i0 + 1, len(centres) - 1), f - i0


for n1, n2 in (((2, 1), (3, 2), (4, 3), (6, 4), (8, 5), (12, 8)) if "lattice" in want else ()):
    cu = -a1 + (np.arange(n1) + 0.5) * 2 * a1 / n1
    cv = -a2 + (np.arange(n2) + 0.5) * 2 * a2 / n2

    def neighbours_unused(x, centres):
        if len(centres) == 1:
            return np.zeros(len(x), int), np.zeros(len(x), int), np.ones(len(x))
        f = np.clip((x - centres[0]) / (centres[1] - centres[0]), 0, len(centres) - 1 - 1e-9)
        i0 = np.floor(f).astype(int)
        return i0, np.minimum(i0 + 1, len(centres) - 1), f - i0

    i0, i1, fu = neighbours(u_p, cu)
    j0, j1, fv = neighbours(v_p, cv)
    L = np.zeros_like(ref)
    for iu, wu in ((i0, 1 - fu), (i1, fu)):
        for jv, wv in ((j0, 1 - fv), (j1, fv)):
            q = mid + cu[iu][:, None] * e1 + cv[jv][:, None] * e2
            L += (wu * wv)[:, None] * light(q, r)
    report(f"lattice {n1}x{n2}", L)


# --- design B: a parallax march against the middle's distances ------------------------------------------------------
def equal_area_square(v):
    a = np.abs(v)
    rr = np.sqrt(np.maximum(1 - a[:, 2], 0))
    big, small = np.maximum(a[:, 0], a[:, 1]), np.minimum(a[:, 0], a[:, 1])
    phi = np.where(big == 0, 0, np.arctan(small / np.where(big == 0, 1, big)) * 2 / np.pi)
    phi = np.where(a[:, 0] < a[:, 1], 1 - phi, phi)
    vv = phi * rr
    uu = rr - vv
    neg = v[:, 2] < 0
    uu, vv = np.where(neg, 1 - vv, uu), np.where(neg, 1 - uu, vv)
    uu = np.where(v[:, 0] >= 0, uu, -uu)
    vv = np.where(v[:, 1] >= 0, vv, -vv)
    return np.stack([uu, vv], 1) * 0.5 + 0.5


def equal_area_direction(s):
    q = s * 2 - 1
    a = np.abs(q)
    sd = 1 - (a[:, 0] + a[:, 1])
    rr = 1 - np.abs(sd)
    phi = np.where(rr == 0, 1, (a[:, 1] - a[:, 0]) / np.where(rr == 0, 1, rr) + 1) * np.pi / 4
    z = np.where(sd >= 0, 1 - rr * rr, -(1 - rr * rr))
    sn = rr * np.sqrt(np.maximum(2 - rr * rr, 0))
    return np.stack([np.where(q[:, 0] >= 0, 1, -1) * np.cos(phi) * sn, np.where(q[:, 1] >= 0, 1, -1) * np.sin(phi) * sn, z], 1)


CELLS = 16
sub = (np.arange(2 * CELLS) + 0.5) / (2 * CELLS)
su, sv = np.meshgrid(sub, sub)
cell_dirs = equal_area_direction(np.stack([su.ravel(), sv.ravel()], 1))
cell_t = hit_distance(np.repeat(mid[None], len(cell_dirs), 0), cell_dirs).reshape(2 * CELLS, 2 * CELLS)
FAR = 1e3
blocks = cell_t.reshape(CELLS, 2, CELLS, 2).transpose(0, 2, 1, 3).reshape(CELLS, CELLS, 4)
hits = np.isfinite(blocks)
cell_mean = np.where(hits.any(2), np.where(hits, blocks, 0).sum(2) / np.maximum(hits.sum(2), 1), FAR)


def distance_cell(dirs):
    s = np.clip(equal_area_square(dirs) * CELLS, 0, CELLS - 1e-6).astype(int)
    return cell_mean[s[:, 1], s[:, 0]]


def distance_smooth(dirs, g=None):
    g = cell_mean if g is None else g
    s = equal_area_square(dirs) * CELLS - 0.5
    s = np.clip(s, 0, CELLS - 1 - 1e-6)
    i0 = np.floor(s).astype(int)
    f = s - i0
    i1 = np.minimum(i0 + 1, CELLS - 1)
    return ((1 - f[:, 0]) * (1 - f[:, 1]) * g[i0[:, 1], i0[:, 0]] + f[:, 0] * (1 - f[:, 1]) * g[i0[:, 1], i1[:, 0]]
            + (1 - f[:, 0]) * f[:, 1] * g[i1[:, 1], i0[:, 0]] + f[:, 0] * f[:, 1] * g[i1[:, 1], i1[:, 0]])


def distance_exact(dirs):
    return np.minimum(hit_distance(np.repeat(mid[None], len(dirs), 0), dirs), FAR)


ts = np.geomspace(0.01, FAR, 64)


def march(distance, centre=None, pts=None, rays=None):
    """The first point of each pixel's reflected ray that lies at or past the probe's surface in its direction, seen
    from the probe at centre (the middle by default); the direction from the probe to that point."""
    centre = mid if centre is None else centre
    p, r = (globals()["p"], globals()["r"]) if pts is None else (pts, rays)
    mid_ = centre
    lo = np.zeros(len(p))
    hi = np.full(len(p), np.nan)
    for t in ts:
        x = p + r * t
        v = x - mid_
        dist = np.linalg.norm(v, axis=1)
        past = dist >= distance(v / dist[:, None])
        new = past & np.isnan(hi)
        hi[new] = t
        lo[np.isnan(hi)] = t
    found = ~np.isnan(hi)
    hi = np.where(found, hi, FAR)
    for _ in range(8):
        t = 0.5 * (lo + hi)
        v = p + r * t[:, None] - mid_
        dist = np.linalg.norm(v, axis=1)
        past = dist >= distance(v / dist[:, None])
        hi = np.where(past, t, hi)
        lo = np.where(past, lo, t)
    v = p + r * hi[:, None] - mid_
    return np.where(found[:, None], v / np.linalg.norm(v, axis=1, keepdims=True), r)


for name, fn in ((("march-cell", distance_cell), ("march-smooth", distance_smooth), ("march-exact", distance_exact))
                 if "march" in want else ()):
    dirs = march(fn)
    report(name, light(np.repeat(mid[None], len(p), 0), dirs))



def probe_distances(q):
    """Mean distance of each of the probe's 16 x 16 cells, 2 x 2 rays each, FAR where no ray hits."""
    t = hit_distance(np.repeat(q[None], len(cell_dirs), 0), cell_dirs).reshape(2 * CELLS, 2 * CELLS)
    b = t.reshape(CELLS, 2, CELLS, 2).transpose(0, 2, 1, 3).reshape(CELLS, CELLS, 4)
    k = np.isfinite(b)
    return np.where(k.any(2), np.where(k, b, 0).sum(2) / np.maximum(k.sum(2), 1), FAR)


for n1, n2 in (((1, 1), (2, 1), (3, 2), (4, 3)) if "hybrid" in want else ()):
    cu = -a1 + (np.arange(n1) + 0.5) * 2 * a1 / n1
    cv = -a2 + (np.arange(n2) + 0.5) * 2 * a2 / n2
    i0, i1, fu = neighbours(u_p, cu)
    j0, j1, fv = neighbours(v_p, cv)
    grids = {(i, j): probe_distances(mid + cu[i] * e1 + cv[j] * e2) for i in range(n1) for j in range(n2)}
    L = np.zeros_like(ref)
    for iu, wu in ((i0, 1 - fu), (i1, fu)):
        for jv, wv in ((j0, 1 - fv), (j1, fv)):
            dirs = np.zeros_like(r)
            for (i, j), g in grids.items():
                m = (iu == i) & (jv == j)
                if m.any():
                    q = mid + cu[i] * e1 + cv[j] * e2
                    dirs[m] = march(lambda v, g=g: distance_smooth(v, g), q, p[m], r[m])
            q = mid + cu[iu][:, None] * e1 + cv[jv][:, None] * e2
            L += (wu * wv)[:, None] * light(q, dirs)
    report(f"hybrid {n1}x{n2}", L)



def block_mean(values, k=4):
    """Mean of the pane's values in k x k blocks of sampled pixels, with each block's pixel count: the error below is
    taken on these, so that pt's per-pixel noise weighs less than the structure of the reflection."""
    bx, by = (xs[seen] // step) // k, (ys[seen] // step) // k
    key = by * 100000 + bx
    u, inv = np.unique(key, return_inverse=True)
    sums = np.bincount(inv, values)
    counts = np.bincount(inv)
    return sums / counts, counts


def errors(L):
    """Mean absolute error of F * L against the reference, relative to the reference's mean, per sampled pixel and on
    4 x 4 blocks: over the pane, and over space."""
    out = []
    for region, mask in (("pane", np.ones(len(L), bool)), ("over space", over_space)):
        if mask.sum() == 0:
            continue
        a, b = luma(F[:, None] * L), luma(F[:, None] * ref)
        a, b = np.where(mask, a, 0), np.where(mask, b, 0)
        pix = np.abs(a - b)[mask].mean() / b[mask].mean()
        am, n = block_mean(a)
        bm, _ = block_mean(b)
        mm, _ = block_mean(mask.astype(float))
        full = mm > 0.999
        blk = np.abs(am - bm)[full].mean() / bm[full].mean() if full.any() else float("nan")
        out.append(f"{region} mae {pix:.3f} block {blk:.3f}")
    return "   ".join(out)


if "spacing" in want:
    os.environ["PT_SEED"] = "1000000007"
    second = light(p + r * 1e-4, r)
    os.environ.pop("PT_SEED")
    report("reference-2", second)
    print(f"  {'noise floor':16s} " + errors(second), flush=True)
    print(f"  {'middle':16s} " + errors(results["middle"]), flush=True)
    for spacing in [float(x) for x in os.environ.get("R383_SPACINGS", "1.0,0.7,0.5,0.4,0.33,0.27,0.22,0.17,0.13").split(",")]:
        n1, n2 = max(1, int(np.ceil(2 * a1 / spacing))), max(1, int(np.ceil(2 * a2 / spacing)))
        cu = -a1 + (np.arange(n1) + 0.5) * 2 * a1 / n1
        cv = -a2 + (np.arange(n2) + 0.5) * 2 * a2 / n2
        i0, i1, fu = neighbours(u_p, cu)
        j0, j1, fv = neighbours(v_p, cv)
        # Each probe's validity: 1 less a smooth step of the share of its rays that hit within 3 cm, which stands in
        # for the engine's share of back-face hits (a probe inside a wall or a frame). The blend weighs the probes by
        # it, and falls back to the plain weights where all its probes are invalid.
        valid = np.ones((n1, n2))
        for i in range(n1):
            for j in range(n2):
                t = hit_distance(np.repeat((mid + cu[i] * e1 + cv[j] * e2)[None], len(cell_dirs), 0), cell_dirs)
                near = (t < 0.03).mean()
                x = np.clip((near - 0.05) / 0.25, 0, 1)
                valid[i, j] = 1 - x * x * (3 - 2 * x)
        L = np.zeros_like(ref)
        total = np.zeros(len(ref))
        plain = np.zeros_like(ref)
        for iu, wu in ((i0, 1 - fu), (i1, fu)):
            for jv, wv in ((j0, 1 - fv), (j1, fv)):
                q = mid + cu[iu][:, None] * e1 + cv[jv][:, None] * e2
                Lq = light(q, r)
                weight = wu * wv * valid[iu, jv]
                L += weight[:, None] * Lq
                total += weight
                plain += (wu * wv)[:, None] * Lq
        L = np.where(total[:, None] > 1e-3, L / np.maximum(total, 1e-3)[:, None], plain)
        name = f"s {spacing:.2f} {n1}x{n2} invalid {int((valid < 0.5).sum())}"
        report(name, L)
        print(f"  {'':16s} " + errors(L), flush=True)

# Images of F * L over the pane, for a look at seams and bands.
img = {}
for name, L in results.items():
    a = np.zeros((h // step + 1, w // step + 1))
    xi, yi = xs[seen] // step, ys[seen] // step
    a[yi, xi] = luma(F[:, None] * L)
    img[name] = a
np.savez_compressed(os.path.join(out, "images.npz"), **img)
json.dump({"pane": int(pane), "pixels": int(count), "f0": f0}, open(os.path.join(out, "pane.json"), "w"))
