"""Research tool code of #47 for #59: an upper bound of the nose lamps' direct light at the regions of the lamp stills,
beside the light that the branch's volume stores there (the GPU's filtered lobes) and that main's volume would store
(the replay's rule "main" on the same dump). Every number is red, in the volume's lobe unit: irradiance / pi in the
scene's radiance unit, which is what a white Lambertian receiver shows (the HDR value before exposure).
- Emitters: the model's glow triangles ahead of z -14 (the nose lamps), front side only (the fixed model's materials
  are single-sided), radiance = emissiveFactor x emissiveStrength, each triangle cut into 16 x 16 pieces. A point behind
  a triangle's plane gets nothing from it; a point that faces away gets nothing. Nothing blocks, so the sum is an upper
  bound of the direct light.
- Points: every pixel of each region box, its place and geometric normal from the dump's distance and normal targets.
- Stored: the pixel's read of volume_receive.glsl (each level's trilinear read at the place moved 0.45 cell along the
  normal, lobes weighted by n^2, the levels blended by levelWeight), red.
usage: lamp_direct.py <model.glb> <lamps folder>"""
import sys, os, math, json, struct
import numpy as np
sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), "replay"))
from replay import *
W, H, FOV = 848, 477, math.pi / 3
TARGET = np.array([0, -1.8, -14.5])
# still number, eye, and the regions: name and world center of a 0.3 m box projected into the still
STILLS = [
    (1, np.array([0, -1.8, -16.0]), [("port inboard", np.array([-0.75, -1.8, -14.7])), ("port above", np.array([-1.35, -1.25, -14.35])),
                                     ("starboard inboard", np.array([0.75, -1.8, -14.7])), ("starboard above", np.array([1.35, -1.25, -14.35]))]),
    (2, np.array([0, -1.6, -18.0]), [("center panel", np.array([0, -1.8, -14.7]))]),
]
glb, folder = sys.argv[1], sys.argv[2]
data = open(glb, "rb").read()
jl = struct.unpack_from("<I", data, 12)[0]; doc = json.loads(data[20:20 + jl]); binoff = 20 + jl + 8
def acc(i):
    a = doc["accessors"][i]; bv = doc["bufferViews"][a["bufferView"]]
    comp = {5126: "f", 5125: "I", 5123: "H", 5121: "B"}[a["componentType"]]; n = {"SCALAR": 1, "VEC2": 2, "VEC3": 3, "VEC4": 4}[a["type"]]
    off = binoff + bv.get("byteOffset", 0) + a.get("byteOffset", 0); stride = bv.get("byteStride", 0) or n * struct.calcsize(comp)
    dt = np.dtype(comp).newbyteorder("<")
    if stride == n * struct.calcsize(comp): return np.frombuffer(data, dtype=dt, count=a["count"] * n, offset=off).reshape(-1, n).astype(float)
    return np.array([np.frombuffer(data, dtype=dt, count=n, offset=off + k * stride) for k in range(a["count"])], float)
def local(node):
    if "matrix" in node: return np.array(node["matrix"]).reshape(4, 4).T
    t = np.array(node.get("translation", [0, 0, 0])); x, y, z, w = node.get("rotation", [0, 0, 0, 1]); s = np.array(node.get("scale", [1, 1, 1]))
    R = np.array([[1 - 2 * (y * y + z * z), 2 * (x * y - z * w), 2 * (x * z + y * w)], [2 * (x * y + z * w), 1 - 2 * (x * x + z * z), 2 * (y * z - x * w)], [2 * (x * z - y * w), 2 * (y * z + x * w), 1 - 2 * (x * x + y * y)]])
    M = np.eye(4); M[:3, :3] = R * s; M[:3, 3] = t; return M
tris = []  # (vertices 3x3, red radiance)
def walk(ni, parent):
    node = doc["nodes"][ni]; M = parent @ local(node)
    if "mesh" in node:
        for prim in doc["meshes"][node["mesh"]]["primitives"]:
            mat = doc["materials"][prim["material"]]
            if "glow" not in mat["name"]: continue
            L = mat.get("emissiveFactor", [0, 0, 0])[0] * mat.get("extensions", {}).get("KHR_materials_emissive_strength", {}).get("emissiveStrength", 1)
            P = acc(prim["attributes"]["POSITION"]); P = (np.c_[P, np.ones(len(P))] @ M.T)[:, :3] * 1.6 + np.array([0, 0, 1])
            idx = acc(prim["indices"]).astype(int).reshape(-1, 3)
            for t in P[idx]:
                if t[:, 2].max() < -14.0: tris.append((t, L))
    for c in node.get("children", []): walk(c, M)
for r in doc["scenes"][0]["nodes"]: walk(r, np.eye(4))
# Sample points: 16 x 16 pieces per triangle (barycentric midpoints of a regular subdivision).
N = 16; bary = []
for i in range(N):
    for j in range(N - i):
        bary.append(((i + 1 / 3) / N, (j + 1 / 3) / N)); 
        if i + j < N - 1: bary.append(((i + 2 / 3) / N, (j + 2 / 3) / N))
bary = np.array(bary)
emit = []
for t, L in tris:
    e1, e2 = t[1] - t[0], t[2] - t[0]; cr = np.cross(e1, e2); area = np.linalg.norm(cr) / 2; ne = cr / (2 * area)
    q = t[0] + bary[:, :1] * e1 + bary[:, 1:] * e2
    emit.append((q, ne, area / len(bary), L, area, "port" if t[:, 0].mean() < 0 else "starboard"))
lampArea = {s: sum(e[4] for e in emit if e[5] == s) for s in ("port", "starboard")}
print(f"lamp triangles: {len(emit)}, front normals of the largest: " + ", ".join(f"{np.round(e[1], 2)}" for e in sorted(emit, key=lambda e: -e[4])[:2]) + f"; area port {lampArea['port']:.3f} m^2, starboard {lampArea['starboard']:.3f} m^2")
def octa(e):
    n = np.array([e[0], e[1], 1 - abs(e[0]) - abs(e[1])])
    if n[2] < 0: n[0], n[1] = (1 - abs(e[1])) * math.copysign(1, e[0]), (1 - abs(e[0])) * math.copysign(1, e[1])
    return n / np.linalg.norm(n)
def rot(axis, a):
    c, s = math.cos(a), math.sin(a)
    return np.array([[1, 0, 0], [0, c, -s], [0, s, c]]) if axis == 0 else np.array([[c, 0, s], [0, 1, 0], [-s, 0, c]])
for still, eye, regions in STILLS:
    pre = f"{folder}/branch/still-{still}"
    v = Volume(pre); dist = np.fromfile(pre + "-distance.bin", np.float32).reshape(H, W); nrm = np.fromfile(pre + "-normals.bin", np.float32).reshape(H, W, 4)
    look = TARGET - eye; yaw = math.atan2(-look[0], -look[2]); pitch = math.atan2(look[1], math.hypot(look[0], look[2])); R = rot(1, yaw) @ rot(0, pitch)
    tanY = math.tan(FOV / 2); tanX = tanY * W / H
    def project(p):
        q = R.T @ (p - eye); return ((q[0] / -q[2] / tanX + 1) / 2 * W, (1 - q[1] / -q[2] / tanY) / 2 * H)
    M = Rules(v, "main")
    for l in (2, 1, 0): M.sweep(l)
    main_lobes = {}
    def lobe_main(l, c, side):
        key = (l, c, side)
        if key not in main_lobes: main_lobes[key] = M.lobe(l, c, side)
        return main_lobes[key]
    def lobe_gpu(l, c, side):
        i = first(l) + cell_index(l, c); return float(v.F[v.FILT + 4 * (i * 12 + side)])
    def stored(p, n, lobe):
        remaining = 1.0; total = 0.0
        for l in range(LEVELS):
            corner, w = v.grid(l); pc = (p - eye - corner) / w; side = side_of(l); guard = 1 if l == LEVELS - 1 else 0
            center = np.clip(-corner / w, side / 2 - guard, side / 2 + guard)
            weight = remaining * min(1.0, max(0.0, 0.5 * REACH - 0.5 - float(np.max(np.abs(pc - center)))))
            if weight == 0: continue
            local_ = np.clip(pc + 0.45 * n - 0.5, 0, side - 1); b0 = np.floor(local_).astype(int); f = local_ - b0; val = 0.0
            for dd in np.ndindex(2, 2, 2):
                wt = np.prod([f[k] if dd[k] else 1 - f[k] for k in range(3)]); cc = tuple(int(x) for x in np.minimum(b0 + np.array(dd), side - 1))
                if wt == 0: continue
                val += wt * sum(n[a] ** 2 * lobe(l, cc, 2 * a + (1 if n[a] < 0 else 0)) for a in range(3) if n[a] != 0)
            total += weight * val; remaining -= weight
        return total
    print(f"== still {still}, eye {eye}")
    for name, center in regions:
        cs = [project(center + np.array([dx, dy, 0])) for dx in (-0.15, 0.15) for dy in (-0.15, 0.15)]
        x0, x1 = int(min(c[0] for c in cs)), int(max(c[0] for c in cs)); y0, y1 = int(min(c[1] for c in cs)), int(max(c[1] for c in cs))
        E = []; Sg = []; Sm = []; seen = {"port": set(), "starboard": set()}; places = []; normals = []
        for y in range(max(y0, 0), min(y1 + 1, H), 2):
            for x in range(max(x0, 0), min(x1 + 1, W), 2):
                if dist[y, x] <= 0: continue
                d = np.array([((x + 0.5) / W * 2 - 1) * tanX, (1 - (y + 0.5) / H * 2) * tanY, -1.0]); d /= np.linalg.norm(d)
                p = eye + (R @ d) * dist[y, x]; n = octa(nrm[y, x, 2:4]); places.append(p); normals.append(n)
                e = 0.0
                for k, (q, ne, dA, L, area, sideName) in enumerate(emit):
                    r = p - q; r2 = np.einsum("ij,ij->i", r, r); rl = np.sqrt(r2)
                    ce = np.maximum(0, r @ ne / rl); cr = np.maximum(0, -(r @ n) / rl)
                    c = ce * cr / r2
                    if c.max() > 0: seen[sideName].add(k)
                    e += L * dA * c.sum()
                E.append(e / math.pi); Sg.append(stored(p, n, lobe_gpu)); Sm.append(stored(p, n, lobe_main))
        cnt = {s: (len(seen[s]), sum(emit[k][4] for k in seen[s]) / lampArea[s]) for s in seen}
        print(f"  {name}: {len(E)} points, mean place {np.round(np.mean(places, 0), 2)}, mean normal {np.round(np.mean(normals, 0), 2)}")
        print(f"    direct upper bound {np.mean(E):.4f}; stored: branch {np.mean(Sg):.4f}, main {np.mean(Sm):.4f}")
        print(f"    lamp triangles that see it: port {cnt['port'][0]} ({cnt['port'][1]:.1%} of its area), starboard {cnt['starboard'][0]} ({cnt['starboard'][1]:.1%} of its area)")
