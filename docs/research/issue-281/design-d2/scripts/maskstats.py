# maskstats.py <mask.bin>: the STBN mask's bytes, read as the core draw reads them (r = sqrt(u), phi = 2 pi u).
import numpy as np, sys
m = np.fromfile(sys.argv[1], dtype=np.uint8).reshape(1024, 1024, 2)
# frames[t, y, x, c]: c 0 radial, 1 angle
F = np.stack([m[(t // 8) * 128:(t // 8 + 1) * 128, (t % 8) * 128:(t % 8 + 1) * 128] for t in range(64)])
u = (F.astype(np.float64) + 0.5) / 256.0
rng = np.random.default_rng(1)
def ks_sqrt(r):  # largest gap between the CDF of r and that of sqrt(U), whose CDF is r^2
    s = np.sort(r.ravel()); n = len(s)
    return np.max(np.abs(np.arange(1, n + 1) / n - s ** 2))
for c, name in ((0, "radial"), (1, "angle")):
    r = np.sqrt(u[..., c])
    print(f"== {name} byte as r = sqrt(u)")
    print(f"  per pixel, 64 frames: mean r^2 {np.mean(r**2, axis=0).mean():.4f} (min {np.mean(r**2, axis=0).min():.4f}, max {np.mean(r**2, axis=0).max():.4f}); KS vs sqrt(U) at pixel (0,0) {ks_sqrt(r[:, 0, 0]):.4f}")
    pf = np.mean(r ** 2, axis=(1, 2))
    print(f"  per frame, 16384 pixels: mean r^2 from {pf.min():.4f} to {pf.max():.4f}; KS frame 0 {ks_sqrt(r[0]):.4f}; KS all {ks_sqrt(r):.4f}")
    h = np.histogram(r.ravel(), bins=8, range=(0, 1))[0] / r.size
    print("  histogram of r over all, 8 bins:", " ".join(f"{x:.4f}" for x in h), " sqrt(U):", " ".join(f"{((i+1)/8)**2-(i/8)**2:.4f}" for i in range(8)))
    for W in (2, 4, 8, 16):
        w = np.stack([np.mean(np.roll(r ** 2, -k, axis=0)[:W], axis=0) for k in range(64)])
        print(f"  windows of {W:2d} frames at a pixel: mean r^2 {w.mean():.4f}, sd {w.std():.4f} (white noise sd {np.sqrt(1/12/W):.4f})")
    n3 = sum(np.roll(np.roll(r ** 2, dy, 1), dx, 2) for dy in (-1, 0, 1) for dx in (-1, 0, 1)) / 9
    print(f"  3x3 neighbours in one frame: mean r^2 {n3.mean():.4f}, sd {n3.std():.4f} (white noise {np.sqrt(1/12/9):.4f})")
    # strata of the 3x3: how many of 4 quarter bins of u are hit
    q = (u[..., c] * 4).astype(int)
    hits = np.zeros(q.shape[:3])
    for b in range(4):
        hits += (sum((np.roll(np.roll(q, dy, 1), dx, 2) == b) for dy in (-1, 0, 1) for dx in (-1, 0, 1)) > 0)
    print(f"  3x3: quarter bins of u hit, mean {hits.mean():.3f} of 4 (white noise {4*(1-(3/4)**9):.3f})")
    # neighbour correlation of u
    a = u[..., c] - 0.5
    print(f"  correlation with the right neighbour {np.mean(a*np.roll(a,-1,2))/np.mean(a*a):+.3f}, with the next frame {np.mean(a*np.roll(a,-1,0))/np.mean(a*a):+.3f}")
# the fringe stand-in: indicator r cos(phi - phi0) > t, 15x15 box means, change between frames
def box(img, k=15):
    c = np.cumsum(np.cumsum(np.pad(img, ((0, 0), (1, 0), (1, 0))), 1), 2)
    return (c[:, k:, k:] - c[:, :-k, k:] - c[:, k:, :-k] + c[:, :-k, :-k]) / (k * k)
def mottle(r, phi, t, phi0):
    ind = (r * np.cos(phi - phi0) > t).astype(np.float64)
    b = box(ind)
    return np.mean(np.abs(np.diff(b, axis=0))), np.mean(ind)
white = rng.random(u.shape)
print("== fringe stand-in: mean |change of 15x15 box mean| between frames, indicator r cos(phi - phi0) > t")
print("  t     phi0   share   correct   old    white")
for t in (-0.6, -0.3, 0.0, 0.3, 0.6):
    for phi0 in (0.0, 0.7, 1.57):
        mc, sh = mottle(np.sqrt(u[..., 0]), 2 * np.pi * u[..., 1], t, phi0)
        mo, _ = mottle(np.sqrt(u[..., 1]), 2 * np.pi * u[..., 0], t, phi0)
        mw, _ = mottle(np.sqrt(white[..., 0]), 2 * np.pi * white[..., 1], t, phi0)
        print(f"  {t:+.1f}  {phi0:.2f}   {sh:.3f}   {mc:.5f}  {mo:.5f}  {mw:.5f}")
