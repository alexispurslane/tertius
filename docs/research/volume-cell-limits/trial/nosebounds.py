import sys, numpy as np
src = open("docs/research/light-volume-walls/tools/glbcell.py").read().split("groups = {}")[0]
sys.argv = ["x", sys.argv[1], "0", "0", "0", "0", "0", "0"]
exec(src)
pts = []
def walk(ni, parent):
    node = doc["nodes"][ni]; M = parent @ local(node)
    if "mesh" in node:
        for prim in doc["meshes"][node["mesh"]]["primitives"]:
            P = acc(prim["attributes"]["POSITION"]); P = (np.c_[P, np.ones(len(P))] @ M.T)[:, :3] * 1.6 + np.array([0, 0, 1])
            mat = doc["materials"][prim.get("material", 0)]["name"] if "material" in prim else ""
            pts.append((mat, P))
    for c in node.get("children", []): walk(c, M)
for r in doc["scenes"][0]["nodes"]: walk(r, np.eye(4))
allp = np.vstack([p for _, p in pts])
print("model bounds", allp.min(0).round(2), allp.max(0).round(2))
for mat, P in pts:
    if "glow" in mat:
        print(mat, P.min(0).round(2), P.max(0).round(2))
nose = allp[allp[:, 2] < -14.0]
print("ahead of z -14: x", nose[:, 0].min().round(2), nose[:, 0].max().round(2), "y", nose[:, 1].min().round(2), nose[:, 1].max().round(2), "z min", nose[:, 2].min().round(2))
