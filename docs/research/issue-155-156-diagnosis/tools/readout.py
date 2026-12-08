# readout.py <diag run> <mesh run> [scene:first-last ...]: the blocker readout of each sample, with truth from the mesh.
import sys, json, numpy as np
sys.path.insert(0, sys.argv[0].rsplit("/", 1)[0])
from mesh import Scene, segment_hits, point_tri_dist, planes_of
D, M = sys.argv[1], sys.argv[2]
SPEC = sys.argv[3:] or ["seat:0-5", "cabin:6-11", "cockpit:12-15"]
NS = 16; REC = 9; HEAD = 6; CR = NS * 3 * 8 * 2 * REC
SIDE = [16, 16, 18]; FIRST = [0, 4096, 8192]
out = []; rows = []
def cell_of(g):
    l = 0 if g < 4096 else 1 if g < 8192 else 2
    r = g - FIRST[l]; s = SIDE[l]
    return l, np.array([r % s, (r // s) % s, r // (s * s)])
def surfaces_in(scene, l, c):
    g = scene.grids[l]; h = g[3]; lo = g[:3] + c * h; hi = lo + h
    m = 0.125 * h
    t, ids = scene.near((lo + hi) / 2, h / 2 + m)
    if len(t) == 0:
        return []
    nrm = np.cross(t[:, 1] - t[:, 0], t[:, 2] - t[:, 0]); area = np.linalg.norm(nrm, axis=1) / 2
    ok = area > 1e-10; t, nrm, area, ids = t[ok], nrm[ok], area[ok], ids[ok]
    nrm = nrm / np.linalg.norm(nrm, axis=1, keepdims=True)
    ax = np.argmax(np.abs(nrm), 1); sg = np.sign(nrm[np.arange(len(nrm)), ax])
    facing = ax * 2 + (sg < 0)
    cen = t.mean(1)
    groups = []
    for f in np.unique(facing):
        k = facing == f
        # distinct surfaces: cluster by the plane's offset along the facing's axis at the cell's middle line, 1/12 cell apart
        off = np.einsum("ij,ij->i", nrm[k], cen[k] - (lo + hi) / 2) / h
        order = np.argsort(off); offs = off[order]; ar = area[k][order]
        start = 0
        for j in range(1, len(offs) + 1):
            if j == len(offs) or offs[j] - offs[j - 1] > 1 / 12:
                groups.append(dict(facing=int(f), offset=float(np.average(offs[start:j], weights=ar[start:j])), area=float(ar[start:j].sum() / h / h), tris=j - start))
                start = j
    return sorted(groups, key=lambda x: -x["area"])
cache = {}
for spec in SPEC:
    scene, rng = spec.split(":"); a0, a1 = map(int, rng.split("-"))
    a = np.fromfile(f"{D}/{scene}.bin", dtype=np.float32).reshape(-1, 4)
    sc = cache.setdefault(scene, Scene(f"{M}/{scene}-mesh"))
    for i in range(a0, a1 + 1):
        h = a[CR + i * HEAD: CR + i * HEAD + HEAD]
        if h[0][0] == -1 and h[0][1] == -1:
            out.append(f"{scene} #{i} not traced"); continue
        p = h[0][:3].astype(np.float64); n = h[1][:3].astype(np.float64); blind = h[1][3]
        share = h[2][:3]; q = (h[2][3], h[3][3]); so = h[3][:3]; sb = h[4][:3]
        wcode = h[5][:3]; wo = np.mod(wcode, 10.0); wb = np.floor(wcode / 10.0 + 1e-4)
        wo = wcode - 10 * np.floor(wcode / 10 + 1e-6); wb = np.floor(wcode / 10 + 1e-6) / 1.0
        out.append(f"\n== {scene} #{i} px {q} p {p.round(3)} n {n.round(2)} share {share.round(2)} seen own {so.round(2)} handed {sb.round(2)} blind {blind:.2f} weights own {wcode.round(3)}")
        tnear, _ = sc.near(p, 3.0)
        for l in range(3):
            for kind in (0, 1):
                for c in range(8):
                    base = (((i * 3 + l) * 8 + c) * 2 + kind) * REC
                    r = a[base: base + REC]
                    front, w, sh, hl = r[0]
                    if front < 0.5 or w <= 0.005:
                        continue
                    start = r[6][:3].astype(np.float64); end = r[7][:3].astype(np.float64)
                    vis, cnt, most, hitBehind = r[4]
                    tt = segment_hits(tnear, start, end)
                    crosses = np.nanmin(tt) if np.any(~np.isnan(tt)) else None
                    L = np.linalg.norm(end - start)
                    lobe = r[8]; lum = float(0.2126 * lobe[0] + 0.7152 * lobe[1] + 0.0722 * lobe[2])
                    row = dict(scene=scene, i=i, level=l, kind="own" if kind == 0 else "handed", c=c, w=float(w), share=float(sh), lum=lum,
                               vis=int(vis), cnt=int(cnt), crossesAt=None if crosses is None else float(crosses * L), length=float(L))
                    along = f"cam sees {int(vis)}/{int(cnt)}; true mesh {'crossed at %.3f m' % (crosses * L) if crosses is not None else 'NOT crossed'} of {L:.3f} m"
                    tag = f"  L{l} {'own' if kind == 0 else 'hd '} c{c} w {w:.3f} share {sh:.2f} light {lum:.3g}"
                    if hl <= -5:
                        out.append(f"{tag} OPEN; {along}")
                        row["open"] = True
                    else:
                        hit = r[1][:3].astype(np.float64); dist = r[1][3]; pn = r[2][:3]; height = r[2][3]
                        bit, cover, slot, gc = r[3]
                        dmesh = float(point_tri_dist(hit, tnear).min()) if len(tnear) else -1
                        hl_, cell = cell_of(int(gc))
                        surf = surfaces_in(sc, hl_, cell)
                        pls = planes_of(sc, int(gc))
                        hb = "off-screen" if hitBehind > 900 else ("in air the camera sees" if hitBehind < -0.03 else "on a visible surface" if hitBehind <= 0.03 else "hidden")
                        out.append(f"{tag} BLOCKED grid {int(hl)} cell {cell} slot {int(slot)} {'SET square' if bit > 0.5 else 'cover only'} (cover {cover:.2f}) "
                                   f"{dist:.3f} m from start, {height:+.3f} m off p's plane, plane n {pn.round(2)} cos {float(np.dot(pn, n)):+.2f}; "
                                   f"hit {hb} ({hitBehind:+.2f}); hit {dmesh*100:.1f} cm from true mesh; {along}; cell planes {len(pls)} vs surfaces {len(surf)}")
                        row.update(open=False, grid=int(hl), cell=cell.tolist(), bit=bool(bit > 0.5), cover=float(cover), dist=float(dist), height=float(height),
                                   cos=float(np.dot(pn, n)), hitc=hb, dmesh=dmesh, planes=len(pls), surfaces=len(surf), gc=int(gc),
                                   planeList=[dict(facing=x["facing"], offset=x["offset"], n=x["n"].round(3).tolist()) for x in pls], surfList=surf[:12])
                    rows.append(row)
json.dump(rows, open(f"{D}/rows.json", "w"))
open(f"{D}/report.txt", "w").write("\n".join(out))
print("\n".join(out))
