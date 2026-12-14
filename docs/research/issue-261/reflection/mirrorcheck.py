# Research of #261: a pane's light against the engine's own view from the eye's mirror image.
#   expected reflection = F(theta) * M(W - 1 - x, y), M the mirror view's scene light with the pane gone
#   pane = reflection + scatter + T * B,  T = (1 - opacity)(1 - F),  B the engine's light behind (frame with glass gone)
# usage: mirrorcheck.py <pane npz> <mirror frame> <behind frame> <split or -> label=<frame with pane> [label=...]
import sys, numpy as np
z = np.load(sys.argv[1]); mask = z["mask"]; h, w = mask.shape
def img(f, name="hdr.f32", c=4):
    a = np.fromfile(f"{f}/{name}", np.float32).reshape(h, w, c)
    return a[..., :3].astype(np.float64) if c == 4 else a[..., 0].astype(np.float64)
mirror, mdist = img(sys.argv[2])[:, ::-1], img(sys.argv[2], "distance.f32", 1)[:, ::-1]
B = img(sys.argv[3])  # behind, for the region split only
split = None if sys.argv[4] == "-" else float(sys.argv[4])
lum = np.array([.2126, .7152, .0722])
C = np.fromfile(f"{sys.argv[2]}/../frame-0/camera.f32", np.float32).reshape(9, 4).astype(np.float64)
xs, ys = np.meshgrid((np.arange(w) + .5) / w * 2 - 1, (np.arange(h) + .5) / h * 2 - 1)
D = C[2, :3] + C[0, :3] * xs[..., None] - C[1, :3] * ys[..., None]
D /= np.linalg.norm(D, axis=-1, keepdims=True)
P, N = z["P"], z["N"]
tp = (P @ N) / (D @ N)
clear = (mdist <= 0) | (mdist > tp * 1.002)
op, base, f0 = float(z["base"][3]), z["base"][:3].astype(np.float64), 0.16 * float(z["refl"]) ** 2
F = f0 + (1 - f0) * (1 - np.clip(z["cos"], 0, 1)) ** 5
T = (1 - op) * (1 - F)
R = F[..., None] * mirror
use = mask & clear
print(f"pane {mask.sum()} px, of which the mirror view sees past the plane at {use.sum()} ({use.sum() / mask.sum():.1%}); "
      f"opacity {op}, F0 {f0:.4f}, mean F {F[use].mean():.4f}")
regions = {"whole": use}
if split is not None:
    regions = {f"over space (B < {split})": use & (B @ lum < split), "over Earth": use & (B @ lum >= split)}
def m(a, r): return a[r].mean(axis=0)
def fmt(v): return f"{v @ lum:.4f} ({v[0]:.4f}, {v[1]:.4f}, {v[2]:.4f})"
for name, r in regions.items():
    print(f"== {name}: {r.sum()} px")
    print(f"  mirror view M                {fmt(m(mirror, r))}")
    print(f"  expected reflection F * M    {fmt(m(R, r))}")
    for a in sys.argv[5:]:
        label, f = a.split("=")
        f, fb = f.split(":")
        Bl = img(fb)
        eng = img(f)
        opl = 0.0 if "clear" in label else op
        Tl = (1 - opl) * (1 - F)
        rest = eng - Tl[..., None] * Bl
        print(f"  {label:14} pane {fmt(m(eng, r))}  T*B {fmt(m(Tl[..., None] * Bl, r))}  pane - T*B {fmt(m(rest, r))}  "
              f"(pane - T*B) / (F*M) {m(rest, r) @ lum / (m(R, r) @ lum):.3f}")
