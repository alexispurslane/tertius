"""Research tool code of #47: the triangles of a glb model inside a box of the shuttle's cabin frame (the art's place
(0, 0, 1) and scale 1.6, no turn), grouped by node, mesh and material: area, mean normal, centroid, the material's
emission, alpha mode and double-sidedness. usage: glbcell.py <model.glb> x0 y0 z0 x1 y1 z1"""
import sys, json, struct
import numpy as np
path = sys.argv[1]; lo = np.array([float(x) for x in sys.argv[2:5]]); hi = np.array([float(x) for x in sys.argv[5:8]])
data = open(path, "rb").read()
jl = struct.unpack_from("<I", data, 12)[0]; doc = json.loads(data[20:20 + jl]); binoff = 20 + jl + 8
def acc(i):
    a = doc["accessors"][i]; bv = doc["bufferViews"][a["bufferView"]]
    comp = {5126: "f", 5125: "I", 5123: "H", 5121: "B"}[a["componentType"]]; n = {"SCALAR": 1, "VEC2": 2, "VEC3": 3, "VEC4": 4}[a["type"]]
    off = binoff + bv.get("byteOffset", 0) + a.get("byteOffset", 0); stride = bv.get("byteStride", 0) or n * struct.calcsize(comp)
    size = struct.calcsize(comp); dt = np.dtype(comp).newbyteorder("<")
    if stride == n * size: return np.frombuffer(data, dtype=dt, count=a["count"] * n, offset=off).reshape(-1, n).astype(float)
    return np.array([np.frombuffer(data, dtype=dt, count=n, offset=off + k * stride) for k in range(a["count"])], float)
def local(node):
    if "matrix" in node: return np.array(node["matrix"]).reshape(4, 4).T
    t = np.array(node.get("translation", [0, 0, 0])); r = node.get("rotation", [0, 0, 0, 1]); s = np.array(node.get("scale", [1, 1, 1]))
    x, y, z, w = r
    R = np.array([[1 - 2 * (y * y + z * z), 2 * (x * y - z * w), 2 * (x * z + y * w)], [2 * (x * y + z * w), 1 - 2 * (x * x + z * z), 2 * (y * z - x * w)], [2 * (x * z - y * w), 2 * (y * z + x * w), 1 - 2 * (x * x + y * y)]])
    M = np.eye(4); M[:3, :3] = R * s; M[:3, 3] = t; return M
groups = {}
def walk(ni, parent):
    node = doc["nodes"][ni]; M = parent @ local(node)
    if "mesh" in node:
        mesh = doc["meshes"][node["mesh"]]
        for prim in mesh["primitives"]:
            P = acc(prim["attributes"]["POSITION"]); P = (np.c_[P, np.ones(len(P))] @ M.T)[:, :3] * 1.6 + np.array([0, 0, 1])
            idx = acc(prim["indices"]).astype(int).reshape(-1, 3) if "indices" in prim else np.arange(len(P)).reshape(-1, 3)
            tri = P[idx]; c = tri.mean(1); sel = np.all((c >= lo) & (c <= hi), axis=1)
            if not sel.any(): continue
            cr = np.cross(tri[sel, 1] - tri[sel, 0], tri[sel, 2] - tri[sel, 0]) / 2; area = np.linalg.norm(cr, axis=1)
            m = doc["materials"][prim.get("material", 0)] if "materials" in doc else {}
            key = (node.get("name", ni), mesh.get("name", node["mesh"]), m.get("name", "?"))
            g = groups.setdefault(key, {"area": 0, "an": np.zeros(3), "cen": np.zeros(3), "mat": m, "n": 0})
            g["area"] += area.sum(); g["an"] += cr.sum(0); g["cen"] += (c[sel] * area[:, None]).sum(0); g["n"] += int(sel.sum())
    for ch in node.get("children", []): walk(ch, M)
for root in doc["scenes"][doc.get("scene", 0)]["nodes"]: walk(root, np.eye(4))
for (nn, mn, matn), g in sorted(groups.items(), key=lambda kv: -kv[1]["area"]):
    m = g["mat"]; an = g["an"]; nrm = an / max(np.linalg.norm(an), 1e-12)
    print(f"node {nn!r} mesh {mn!r} material {matn!r}: {g['n']} triangles, area {g['area']:.4f} m², net oriented area {np.linalg.norm(an):.4f} along {np.round(nrm, 2)}, centroid {np.round(g['cen'] / g['area'], 2)}; "
          f"emissive {m.get('emissiveFactor')}, alpha {m.get('alphaMode', 'OPAQUE')}, double-sided {m.get('doubleSided', False)}, extensions {list(m.get('extensions', {}).keys())}, base {m.get('pbrMetallicRoughness', {}).get('baseColorFactor')}")
