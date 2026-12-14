# #383 reflection table: a take's own light on the pane against F * (the mirror view), over the whole pane,
# over space (no opaque surface behind the pane) and over everything else, plus the per-pixel error.
# usage: table.py <pane npz> <mirror frame> label=<own-light frame> ...
import sys, numpy as np
z = np.load(sys.argv[1]); m = z["mask"]; h, w = m.shape
lum = np.array([.2126, .7152, .0722])
def img(f):
    return np.fromfile(f"{f}/hdr.f32", np.float32).reshape(h, w, 4)[..., :3].astype(float) @ lum
M = img(sys.argv[2])[:, ::-1]
f0 = 0.16 * float(z["refl"]) ** 2
F = f0 + (1 - f0) * (1 - np.clip(z["cos"], 0, 1)) ** 5
R = F * M
for a in sys.argv[3:]:
    label, f = a.split("=")
    e = img(f)
    dist = np.fromfile(f"{f}/distance.f32", np.float32).reshape(h, w)
    parts = [("whole", m), ("space", m & (dist <= 0)), ("other", m & (dist > 0))]
    out = []
    for name, k in parts:
        if k.sum() == 0: continue
        ratio = e[k].mean() / R[k].mean()
        mae = np.abs(e[k] - R[k]).mean() / R[k].mean()
        out.append(f"{name} {k.sum()}px ref {R[k].mean():.4f} own {e[k].mean():.4f} ratio {ratio:.3f} rel-MAE {mae:.3f}")
    print(f"{label:8} " + " | ".join(out))
