# Research of #261: a pane's own light (transmittance forced to 0) against F(theta) times the mirror view, in blocks.
# usage: owncheck.py <pane npz> <mirror frame> label=<own-light frame> ...
import sys, numpy as np
z = np.load(sys.argv[1]); m = z["mask"]; h, w = m.shape
lum = np.array([.2126, .7152, .0722])
def img(f, n="hdr.f32", c=4):
    a = np.fromfile(f"{f}/{n}", np.float32).reshape(h, w, c)
    return a[..., :3].astype(float) @ lum if c == 4 else a[..., 0].astype(float)
M = img(sys.argv[2])[:, ::-1]
f0 = 0.16 * float(z["refl"]) ** 2
F = f0 + (1 - f0) * (1 - np.clip(z["cos"], 0, 1)) ** 5
R = F * M
print(f"pane {m.sum()} px, F0 {f0:.4f}, mean F {F[m].mean():.4f}, mirror view mean {M[m].mean():.4f}, expected F*M {R[m].mean():.4f}")
for a in sys.argv[3:]:
    label, f = a.split("=")
    e = img(f)
    print(f"  {label:10} pane own light {e[m].mean():.4f}  ratio to F*M {e[m].mean() / R[m].mean():.3f}")
