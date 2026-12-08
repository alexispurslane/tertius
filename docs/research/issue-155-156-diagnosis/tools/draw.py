# draw.py <diag run> <map run> <out> <scene> <scale> x0 y0 x1 y1 <levels>: still and blind map crops side by side, with
# the blocking points of the samples' lines drawn: red = false (the line clears the mesh), cyan = real (the line crosses it).
import sys, json, numpy as np
from PIL import Image, ImageDraw
D, MAP, OUT, SC = sys.argv[1:5]; K = int(sys.argv[5]); x0, y0, x1, y1 = map(int, sys.argv[6:10]); LV = [int(c) for c in sys.argv[10]]
NS = 16; REC = 9; HEAD = 6; CR = NS * 3 * 8 * 2 * REC
a = np.fromfile(f"{D}/{SC}.bin", dtype=np.float32).reshape(-1, 4)
rows = [r for r in json.load(open(f"{D}/rows.json")) if r["scene"] == SC]
X, U = [], []
vw = vh = None
for r in rows:
    kind = 0 if r["kind"] == "own" else 1
    b = (((r["i"] * 3 + r["level"]) * 8 + r["c"]) * 2 + kind) * REC
    st, en, px = a[b + 6][:3], a[b + 7][:3], a[b + 5]
    for w, uv in ((st, px[:2]), (en, px[2:])):
        X.append(w); U.append(uv)
for i in sorted({r["i"] for r in rows}):
    h = a[CR + i * HEAD: CR + i * HEAD + HEAD]; vw, vh = h[4][3], h[5][3]
X = np.array(X, float); U = np.array(U, float)
ok = (U[:, 0] > 0) & (U[:, 0] < vw) & (U[:, 1] > 0) & (U[:, 1] < vh)
X, U = X[ok], U[ok]
A = []
for (x, y, z), (u, v) in zip(X, U):
    A.append([x, y, z, 1, 0, 0, 0, 0, -u * x, -u * y, -u * z, -u]); A.append([0, 0, 0, 0, x, y, z, 1, -v * x, -v * y, -v * z, -v])
P = np.linalg.svd(np.array(A))[2][-1].reshape(3, 4)
def proj(w):
    q = P @ np.append(w, 1.0); return q[:2] / q[2]
err = np.median([np.linalg.norm(proj(x) - u) for x, u in zip(X, U)])
still = Image.open(f"{MAP}/{SC}.png").convert("RGB"); blindp = Image.open(f"{MAP}/{SC}-blind.png").convert("RGB")
sx, sy = still.width / vw, still.height / vh
tiles = []
for im in (still, blindp):
    c = im.crop((x0, y0, x1, y1)).resize(((x1 - x0) * K, (y1 - y0) * K), Image.LANCZOS); d = ImageDraw.Draw(c)
    def to(px): return ((px[0] * sx - x0) * K, (px[1] * sy - y0) * K)
    for r in rows:
        if r["open"] or r["level"] not in LV:
            continue
        kind = 0 if r["kind"] == "own" else 1
        b = (((r["i"] * 3 + r["level"]) * 8 + r["c"]) * 2 + kind) * REC
        x, y = to(proj(a[b + 1][:3].astype(float)))
        col = (255, 40, 40) if r["crossesAt"] is None else (40, 230, 255)
        rad = 3 + 6 * r["w"]
        d.ellipse((x - rad, y - rad, x + rad, y + rad), outline=col, width=2)
    for i in sorted({r["i"] for r in rows}):
        h = a[CR + i * HEAD: CR + i * HEAD + HEAD]
        x, y = to((h[2][3] + 0.5, h[3][3] + 0.5))
        d.line((x - 7, y, x + 7, y), fill=(255, 255, 0), width=2); d.line((x, y - 7, x, y + 7), fill=(255, 255, 0), width=2)
        d.text((x + 6, y - 14), f"#{i}", fill=(255, 255, 0))
    tiles.append(c)
W = sum(t.width for t in tiles) + 8; H = tiles[0].height
sheet = Image.new("RGB", (W, H), (255, 255, 255)); sheet.paste(tiles[0], (0, 0)); sheet.paste(tiles[1], (tiles[0].width + 8, 0)); sheet.save(OUT)
print(f"{SC}: projection fit median error {err:.2f} px over {len(X)} points")
