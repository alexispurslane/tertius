# maps.py <mask.bin>: the fringe stand-in for disk maps of the mask's two bytes. Lines r cos(phi - phi0) > t, and
# rings r > t; the mean |change of the 15 x 15 box mean| between frames, and of the 3 x 3 mean.
import numpy as np, sys
m = np.fromfile(sys.argv[1], dtype=np.uint8).reshape(1024, 1024, 2)
F = np.stack([m[(t // 8) * 128:(t // 8 + 1) * 128, (t % 8) * 128:(t % 8 + 1) * 128] for t in range(64)])
u = (F.astype(np.float64) + 0.5) / 256.0
R, A = u[..., 0], u[..., 1]
rng = np.random.default_rng(2)
W1, W2 = rng.random(R.shape), rng.random(R.shape)
# a second read of the radial byte: the cell moved by (37, 71) and the frame by 32
R2 = np.roll(np.roll(np.roll(R, 37, 1), 71, 2), 32, 0)
gold = (np.arange(64)[:, None, None] * 0.6180339887) % 1.0
def concentric(a, b):
    a, b = 2 * a - 1, 2 * b - 1
    big = np.abs(a) > np.abs(b)
    r = np.where(big, a, b)
    phi = np.where(big, np.pi / 4 * b / np.where(a == 0, 1, a), np.pi / 2 - np.pi / 4 * a / np.where(b == 0, 1, b))
    return np.abs(r), np.where(r < 0, phi + np.pi, phi)
maps = {
    "correct (r radial, phi angle)": (np.sqrt(R), 2 * np.pi * A),
    "old (r angle, phi radial)": (np.sqrt(A), 2 * np.pi * R),
    "(a) r radial+gold, phi angle": (np.sqrt((R + gold) % 1), 2 * np.pi * A),
    "(b) r radial, phi 2nd radial": (np.sqrt(R), 2 * np.pi * R2),
    "(c) white": (np.sqrt(W1), 2 * np.pi * W2),
    "concentric (x radial, y angle)": concentric(R, A),
    "concentric (x angle, y radial)": concentric(A, R),
}
def box(img, k):
    c = np.cumsum(np.cumsum(np.pad(img, ((0, 0), (1, 0), (1, 0))), 1), 2)
    return (c[:, k:, k:] - c[:, :-k, k:] - c[:, k:, :-k] + c[:, :-k, :-k]) / (k * k)
def change(ind, k=15):
    return np.mean(np.abs(np.diff(box(ind, k), axis=0)))
print(f"{'map':34s} {'x>.3':>7s} {'y>.3':>7s} {'d>.3':>7s} {'x>.6':>7s} {'y>.6':>7s} {'r>.5':>7s} {'r>.8':>7s} {'r>.95':>7s}")
for name, (r, phi) in maps.items():
    x, y = r * np.cos(phi), r * np.sin(phi)
    d = r * np.cos(phi - 0.7)
    vals = [change((x > .3) * 1.), change((y > .3) * 1.), change((d > .3) * 1.), change((x > .6) * 1.), change((y > .6) * 1.),
            change((r > .5) * 1.), change((r > .8) * 1.), change((r > .95) * 1.)]
    print(f"{name:34s} " + " ".join(f"{v:7.4f}" for v in vals))
