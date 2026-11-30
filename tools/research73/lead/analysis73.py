"""Research tool code of #73: the comparison of the places where the light volume evaluates the lights, from two packed
dumps of the research hook (research/issue-73-dump) taken one tick apart in one GPU job.

For each candidate it builds every cell face's first-bounce light (the variant's light at the face, reflected by the
face's own paint), carries it through the restriction to the coarser grids, replays both bounces (replay67.py) and
reads #67's six screen regions. It prints, per candidate: the rail's outgoing light in both frames, the region means
and their step, the distance from the estimate's place to the face's own captured fragments per grid, and the count
of estimates.

usage: analysis73.py <frame a.npz> <pose a.json> <frame b.npz> <pose b.json>"""
import json
import math
import sys

import numpy as np

import load73 as L
import replay67 as r

REGIONS = {"dark canopy": (1100, 150, 150, 100), "overhead panel": (770, 65, 120, 130), "left wall": (20, 350, 200, 150),
           "cabin floor": (700, 600, 200, 80), "console beside the display": (852, 515, 30, 25), "right wall": (980, 560, 70, 140)}
FOV = math.pi / 3


def quat_matrix(q):
    x, y, z, w = q
    return np.array([[1 - 2 * (y * y + z * z), 2 * (x * y - z * w), 2 * (x * z + y * w)],
                     [2 * (x * y + z * w), 1 - 2 * (x * x + z * z), 2 * (y * z - x * w)],
                     [2 * (x * z - y * w), 2 * (y * z + x * w), 1 - 2 * (x * x + y * y)]])


def octa(e):
    n = np.stack([e[..., 0], e[..., 1], 1 - abs(e[..., 0]) - abs(e[..., 1])], -1)
    neg = n[..., 2] < 0
    fx = (1 - abs(e[..., 1])) * np.sign(e[..., 0])
    fy = (1 - abs(e[..., 0])) * np.sign(e[..., 1])
    n[..., 0] = np.where(neg, fx, n[..., 0])
    n[..., 1] = np.where(neg, fy, n[..., 1])
    return n / np.linalg.norm(n, axis=-1, keepdims=True)


def camera(pose_file):
    d = json.load(open(pose_file))
    p = [e for e in d["entities"] if e["id"] == d["camera"]][0]["pose"]
    return np.array(p["position"]), quat_matrix(p["rotation"]), d["tick"]


def cell_of(k):
    cell, side = divmod(int(k), 6)
    level = 2 if cell >= r.FIRST[2] else 1 if cell >= r.FIRST[1] else 0
    n = r.SIDE[level]
    loc = cell - r.FIRST[level]
    return level, np.array([loc % n, (loc // n) % n, loc // (n * n)]), side


def tile_of(level, c):
    n = 2 * ((r.SIDE[level] // 2 + 3) // 4)
    shift = 2 * n - r.SIDE[level] // 2
    t = (c + shift) // 4
    return level * 64 + t[0] + n * (t[1] + n * t[2]), 4 * t - shift


def axis_normal(side):
    n = np.zeros(3)
    n[side // 2] = 1.0 if side % 2 == 0 else -1.0
    return n


def normalized_or(v, fallback):
    length = np.linalg.norm(v)
    return v / length if length > 0 else fallback


class Frame:
    """One frame's packed dump with the derived per-face data that every candidate needs."""

    def __init__(self, path, pose):
        self.P = P = L.Packed(path)
        self.position, self.rotation, self.tick = camera(pose)
        self.own_color = self.own(P.flat_color)
        self.own_paint = np.any(self.own_color > 0.5, axis=1)
        self.paint_faces = np.nonzero(self.own_paint)[0]
        missing = [k for k in self.paint_faces if int(k) not in P.index]
        assert not missing, f"{len(missing)} faces with own paint have no research light"
        self.rows = np.array([P.index[int(k)] for k in self.paint_faces])
        # The group light that the outgoing pass gave each face with own paint (tileIndex).
        self.main_light = np.zeros((len(self.paint_faces), 6))
        self.meta = []
        for j, k in enumerate(self.paint_faces):
            level, c, side = cell_of(k)
            tile, origin = tile_of(level, c)
            self.main_light[j, 0:3] = P.group_total[tile, side]
            self.main_light[j, 3:6] = P.group_gray[tile, side]
            self.meta.append((level, c, side, tile, origin))
        stored = P.light[self.rows, 0]
        self.main_check = float(np.abs(stored - self.main_light).max())

    def children(self, level, parent_c):
        """The cells of the finer grid that the restriction adds into a parent cell, or none."""
        g, f = self.P.grids[level], self.P.grids[level - 1]
        first = 2 * parent_c + np.round((g[0:3] - f[0:3]) / f[3]).astype(int)
        if np.any(first < -1) or np.any(first >= r.SIDE[level - 1]):
            return []
        out = []
        for i in range(8):
            c = first + np.array([i & 1, (i >> 1) & 1, i >> 2])
            if np.all((c >= 0) & (c < r.SIDE[level - 1])):
                out.append(c)
        return out

    def restricted(self, flat_final, level_from):
        """For each face of the levels above `level_from`: 0.25 times the sum of its children's final values."""
        out = np.zeros_like(flat_final)
        for level in range(max(1, level_from), r.LEVELS):
            n = r.SIDE[level]
            for i in range(n ** 3):
                pc = np.array([i % n, (i // n) % n, i // (n * n)])
                kids = self.children(level, pc)
                if not kids:
                    continue
                base = (r.FIRST[level] + i) * 6
                for c in kids:
                    kb = (r.FIRST[level - 1] + c[0] + r.SIDE[level - 1] * (c[1] + r.SIDE[level - 1] * c[2])) * 6
                    out[base:base + 6] += 0.25 * flat_final[kb:kb + 6]
        return out

    def own(self, flat_color):
        restricted = self.restricted(flat_color, 1)
        return flat_color - np.round(restricted)

    def sources(self, light):
        """The final first-bounce source of every face (area x radiance) for a per-face light (n, 6) on the faces with own
        paint: the dump's source plus the change of their reflected light, carried through the restriction."""
        delta_own = np.zeros((r.CELLS * 6, 3))
        col = self.own_color[self.paint_faces]
        delta_own[self.paint_faces] = (r.reflected(col, light[:, 0:3], light[:, 3:6])
                                       - r.reflected(col, self.main_light[:, 0:3], self.main_light[:, 3:6]))
        delta = delta_own.copy()
        for level in range(1, r.LEVELS):
            # each level adds its children's final change, which already holds the finer levels' restriction
            delta += self.restricted_level(delta, level)
        return self.P.flat_source + delta

    def restricted_level(self, flat, level):
        out = np.zeros_like(flat)
        n = r.SIDE[level]
        for i in range(n ** 3):
            pc = np.array([i % n, (i // n) % n, i // (n * n)])
            kids = self.children(level, pc)
            base = (r.FIRST[level] + i) * 6
            for c in kids:
                kb = (r.FIRST[level - 1] + c[0] + r.SIDE[level - 1] * (c[1] + r.SIDE[level - 1] * c[2])) * 6
                out[base:base + 6] += 0.25 * flat[kb:kb + 6]
        return out

    def replay(self, flat_source):
        class Input:
            pass
        x = Input()
        x.grids = self.P.grids
        x.area, x.color = self.P.area, self.P.color
        x.source = [L.Packed.level(flat_source, l) for l in range(r.LEVELS)]
        return r.Frame.replay(x)

    def regions(self, diffuse):
        z = self.P.z
        Wd, H = (int(v) for v in z["size"])
        pix, dist, nrm = z["pixels"], z["distance"].astype(np.float64), octa(z["octa"].astype(np.float64))
        keep = dist > 0
        tanY = math.tan(FOV / 2)
        tanX = tanY * Wd / H
        xs, ys = pix[:, 0], pix[:, 1]
        d = np.stack([((xs + 0.5) / Wd * 2 - 1) * tanX, (1 - (ys + 0.5) / H * 2) * tanY, -np.ones(len(xs))], -1)
        d /= np.linalg.norm(d, axis=-1, keepdims=True)
        places = (d @ self.rotation.T) * dist[:, None]
        _, _, blend = r.read_pixels(self.P.grids, diffuse, places[keep], nrm[keep])
        s = Wd / 1280
        out = {}
        for name, (x0, y0, w0, h0) in REGIONS.items():
            inside = ((xs >= int(x0 * s)) & (xs < int((x0 + w0) * s)) & (ys >= int(y0 * s)) & (ys < int((y0 + h0) * s)))[keep]
            out[name] = float(blend[inside, 0].mean())
        return out

    # The places of the estimates, relative to the camera (m).
    def block_place(self, level, side, origin, size):
        P = self.P
        g = P.grids[level]
        nsum, psum, wsum = np.zeros(3), np.zeros(3), 0.0
        for i in range(size ** 3):
            c = origin + np.array([i % size, (i // size) % size, i // (size * size)])
            if not np.all((c >= 0) & (c < r.SIDE[level])):
                continue
            k = P.face if False else None
            k = (r.FIRST[level] + c[0] + r.SIDE[level] * (c[1] + r.SIDE[level] * c[2])) * 6 + side
            if np.all(P.flat_color[k] == 0):
                continue
            a = P.flat_area[k]
            nsum += a[0:3]
            psum += a[3] * (c + 0.5)
            wsum += a[3]
        if wsum <= 0:
            return None
        n = normalized_or(nsum, axis_normal(side))
        return g[0:3] + psum / wsum * g[3] + 0.5 * g[3] * n

    def face_geometry(self, j):
        """For the face j of paint_faces: its normal, its cell's center, its surface place and its fragment places."""
        P = self.P
        k = int(self.paint_faces[j])
        level, c, side, tile, origin = self.meta[j]
        g = P.grids[level]
        a = P.flat_area[k]
        n = normalized_or(a[0:3], axis_normal(side))
        center = g[0:3] + (c + 0.5) * g[3]
        surface = g[0:3] + (c + P.place[k, 0:3] / (1024.0 * max(a[3], 1.0))) * g[3]
        count = min(int(P.place[k, 3]), 16)
        s = P.samples[self.rows[j], :count].astype(np.float64)
        fragments = g[0:3] + (c + s[:, 0:3] / 256.0) * g[3]
        return level, n, center, surface, fragments


def nearest(place, fragments):
    if place is None or len(fragments) == 0:
        return np.nan
    return float(np.linalg.norm(fragments - place, axis=-1).min())


def groups_of(frame):
    """The faces with own paint of each lighting group and side: {(tile, side): [j, ...]}."""
    out = {}
    for j, (level, c, side, tile, origin) in enumerate(frame.meta):
        out.setdefault((tile, side), []).append(j)
    return out


def components(frame, members):
    """The members split into sets whose cells touch (26 neighbours)."""
    cells = {j: frame.meta[j][1] for j in members}
    left, out = set(members), []
    while left:
        seed = left.pop()
        part, todo = [seed], [seed]
        while todo:
            j = todo.pop()
            for o in list(left):
                if np.abs(cells[o] - cells[j]).max() <= 1:
                    left.remove(o)
                    part.append(o)
                    todo.append(o)
        out.append(part)
    return out


def member_surface(frame, geometry, members, split):
    """Candidate 3: each group's estimate at the member surface place nearest the members' mean surface place, the group
    split into touching parts if `split`. Returns the light per face, the estimate's place per face, and the count."""
    light = np.zeros((len(frame.paint_faces), 6))
    place = [None] * len(frame.paint_faces)
    count = 0
    for key, js in members.items():
        for part in (components(frame, js) if split else [js]):
            w = np.array([frame.P.flat_area[int(frame.paint_faces[j]), 3] for j in part])
            surf = np.array([geometry[j][3] for j in part])
            mean = (w[:, None] * surf).sum(0) / w.sum()
            rep = part[int(np.argmin(np.linalg.norm(surf - mean, axis=-1)))]
            at = geometry[rep][3] + 0.1 * frame.P.grids[geometry[rep][0]][3] * geometry[rep][1]
            for j in part:
                light[j] = frame.P.light[frame.rows[rep], 6]
                place[j] = at
            count += 1
    return light, place, count


def candidates(frame):
    """{name: (light per face (n, 6), estimate place per face, shadow lookup place per face, count of estimates)}."""
    P, n = frame.P, len(frame.paint_faces)
    geometry = [frame.face_geometry(j) for j in range(n)]
    members = groups_of(frame)
    group_place = [frame.block_place(m[0], m[2], m[4], 4) for m in frame.meta]
    two_place, two_keys = [], set()
    for (level, c, side, tile, origin) in frame.meta:
        o2 = origin + 2 * ((c - origin) // 2)
        two_place.append(frame.block_place(level, side, o2, 2))
        two_keys.add((level, side, tuple(o2)))
    def per_face(v):
        return P.light[frame.rows, v]
    def pushed(base, push):
        return [geometry[j][base] + push * P.grids[geometry[j][0]][3] * geometry[j][1] for j in range(n)]
    out = {}
    out["1 main 4x4x4 groups"] = (frame.main_light, group_place, group_place, len(members))
    out["2 groups of 2x2x2"] = (per_face(1), two_place, two_place, len(two_keys))
    for split in (False, True):
        light, place, count = member_surface(frame, geometry, members, split)
        name = "3b member surface, split where apart" if split else "3a member surface, no split"
        out[name] = (light, place, place, count)
    out["4 per face cheap term, shadow per group"] = (per_face(7), pushed(3, 0.1), group_place, n)
    out["5 per face, center +0.5 cell"] = (per_face(2), pushed(2, 0.5), pushed(2, 0.5), n)
    out["5' per face, center +0.25 cell"] = (per_face(3), pushed(2, 0.25), pushed(2, 0.25), n)
    out["5'' per face, center +0"] = (per_face(4), pushed(2, 0.0), pushed(2, 0.0), n)
    out["6 per face, stored surface place"] = (per_face(5), pushed(3, 0.0), pushed(3, 0.0), n)
    out["6' per face, stored surface place +0.1 cell"] = (per_face(6), pushed(3, 0.1), pushed(3, 0.1), n)
    if P.light.shape[1] > 10:
        def axis_place(push):
            out = []
            for j in range(n):
                level, nrm, center, surface, frags = geometry[j]
                at = center.copy()
                ax = frame.meta[j][2] // 2
                at[ax] = surface[ax]
                out.append(at + push * P.grids[level][3] * nrm)
            return out
        out["6a per face, one word: offset along the axis"] = (per_face(10), axis_place(0.0), axis_place(0.0), n)
        out["6a' per face, one word, +0.1 cell"] = (per_face(11), axis_place(0.1), axis_place(0.1), n)
    fragments = int(sum(min(int(P.place[int(k), 3]), 10 ** 9) for k in frame.paint_faces))
    out["7 per fragment (yardstick)"] = (per_face(8), [None] * n, [None] * n, fragments)
    out["x main without the sun"] = (per_face(9), group_place, group_place, len(members))
    return out, geometry


def rail_faces(frame):
    """The rail's top: faces of the 0.5 m grid, side +y, with the yellow trim's paint, within 0.8 m of (1.75, -1.71, -2.75)
    m from the camera."""
    out = []
    for j, (level, c, side, tile, origin) in enumerate(frame.meta):
        if level != 1 or side != 2:
            continue
        k = int(frame.paint_faces[j])
        a = frame.P.flat_area[k, 3]
        paint = frame.own_color[k] / max(a, 1)
        center = frame.P.grids[1][0:3] + (c + 0.5) * 0.5
        if paint[0] > 30 and paint[1] > 18 and np.linalg.norm(center - np.array([1.75, -1.71, -2.75])) < 0.8:
            out.append(j)
    return out


def main(a_npz, a_pose, b_npz, b_pose):
    frames = [Frame(a_npz, a_pose), Frame(b_npz, b_pose)]
    for f in frames:
        print(f"tick {f.tick}: camera {np.round(f.position, 4).tolist()} m; grids {np.round(f.P.grids, 3).tolist()}; "
              f"faces with own paint {len(f.paint_faces)}; stored main light against the group array: {f.main_check:.2e}")
    results = {}
    for fi, f in enumerate(frames):
        cands, geometry = candidates(f)
        rail = rail_faces(f)
        base = f.replay(f.P.flat_source)
        check = max(float(np.abs(base["diffuse"][l][..., 0:3] - L.Packed.level(f.P.diffuse.reshape(r.CELLS * 6, 4), l)[..., 0:3]).max())
                    for l in range(r.LEVELS))
        print(f"tick {f.tick}: replay of the dump against the dump's lobes, largest difference {check:.2e}; rail faces "
              f"{[tuple(f.meta[j][1].tolist()) for j in rail]}")
        col = f.own_color[f.paint_faces]
        levels = np.array([m[0] for m in f.meta])
        truth = r.reflected(col, cands["7 per fragment (yardstick)"][0][:, 0:3], cands["7 per fragment (yardstick)"][0][:, 3:6])
        for name, (light, place, shadow, count) in cands.items():
            sent = r.reflected(col, light[:, 0:3], light[:, 3:6])
            # The wrong first-bounce light (area x radiance, rgb summed) over the right one, per grid.
            wrong = {l: float(np.abs(sent - truth)[levels == l].sum() / max(truth[levels == l].sum(), 1e-9))
                     for l in range(r.LEVELS)}
            src = f.sources(light)
            rep = f.replay(src)
            regions = f.regions(rep["diffuse"])
            col = f.own_color[f.paint_faces]
            out = r.reflected(col, light[:, 0:3], light[:, 3:6]) / np.maximum(f.P.flat_area[f.paint_faces, 3:4], 1)
            rail = [float(out[j, 0]) for j in rail_faces(f)]
            dist = {l: [] for l in range(r.LEVELS)}
            sdist = {l: [] for l in range(r.LEVELS)}
            for j in range(len(f.paint_faces)):
                level, n, center, surface, fragments = geometry[j]
                dist[level].append(nearest(place[j], fragments) if place[j] is not None else 0.0)
                sdist[level].append(nearest(shadow[j], fragments) if shadow[j] is not None else 0.0)
            results.setdefault(name, []).append(dict(regions=regions, rail=rail, count=count, dist=dist, sdist=sdist, wrong=wrong))
            print(f"  {name}: rail {np.round(rail, 4).tolist()}, count {count}", flush=True)
    np.save("analysis73-results.npy", results, allow_pickle=True)
    print()
    print("| Candidate | rail red a | rail red b | estimates (b) | wrong light / right light, grids 0.25, 0.5, 1 (b) | place to own surface, max / median (m), grids 0.25, 0.5, 1 | shadow lookup to own surface, max / median (m) | " + " | ".join(f"{n} step" for n in REGIONS) + " |")
    for name, (ra, rb) in results.items():
        def stats(d):
            return ", ".join(f"{np.nanmax(d[l]):.2f} / {np.nanmedian(d[l]):.2f}" for l in range(r.LEVELS))
        steps = " | ".join(f"{rb['regions'][n] - ra['regions'][n]:+.4f}" for n in REGIONS)
        print(f"| {name} | {max(ra['rail'], default=0):.3f} | {max(rb['rail'], default=0):.3f} | {rb['count']} | {', '.join(f"{rb['wrong'][l]:.2f}" for l in range(r.LEVELS))} | {stats(rb['dist'])} | {stats(rb['sdist'])} | {steps} |")
    print()
    print("Region means a -> b:")
    for name, (ra, rb) in results.items():
        print(f"  {name}: " + "; ".join(f"{n} {ra['regions'][n]:.4f} -> {rb['regions'][n]:.4f}" for n in REGIONS))


if __name__ == "__main__":
    main(*sys.argv[1:5])
