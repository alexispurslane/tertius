"""Research tool (issue #48, the A2 prototype, take 2): compares the sphere frames of the A2Takes measurement
(a2-takes.cs.txt; copy it to tests/Tertius.Rendering.Tests/A2Takes.cs to run it) with the switch at 0 and at 1. The
frames are 256 x 256, the sphere of radius 0.5 m sits at (0, 0, -1.4) m, and the camera at the origin looks along -z
with a vertical field of view of 60 degrees.

For each pair of side-by-side pixels on the sphere, the tool takes the change of red between them: in the HDR as a share
of the pair's mean, and in 8-bit levels of the PNG. A pair lies on a face line where the cell face of the two pixels'
normals differs (the side of the normal's largest component, as the capture assigns a surface to a cell face). The tool
prints, for each switch, the largest change on the face lines and the largest change elsewhere on the sphere, and the
largest growth of a face-line pair's change from switch 0 to switch 1. With --crop, it writes a crop around the
+x/+z face line: switch 0, switch 1 and the absolute difference of the PNGs times 16, enlarged 3 times.
usage: a2-take2.py <folder> <scene> [--crop <out.png>]"""
import argparse
import subprocess
from pathlib import Path

import numpy as np

SIZE = 256
CENTER = np.array([0.0, 0.0, -1.4])
RADIUS = 0.5


def hdr(folder, scene, label):
    a = np.fromfile(Path(folder) / f"take2-{scene}-{label}.f32", dtype=np.float32)
    return a.reshape(SIZE, SIZE, 4)[..., 0].astype(np.float64)


def png(folder, scene, label):
    raw = subprocess.run(["magick", str(Path(folder) / f"take2-{scene}-{label}.png"), "-depth", "8", "rgb:-"],
                         check=True, capture_output=True).stdout
    return np.frombuffer(raw, dtype=np.uint8).reshape(SIZE, SIZE, 3)[..., 0].astype(np.float64)


def normals():
    """The sphere's normal at each pixel, whether the pixel's ray meets the sphere, and the cosine between the normal
    and the way back to the camera."""
    tan = np.tan(np.pi / 6)
    px = (np.arange(SIZE) + 0.5) / SIZE * 2 - 1
    x, y = np.meshgrid(px * tan, -px * tan)
    rays = np.stack([x, y, -np.ones_like(x)], axis=-1)
    rays /= np.linalg.norm(rays, axis=-1, keepdims=True)
    b = rays @ CENTER
    disc = b * b - (CENTER @ CENTER - RADIUS * RADIUS)
    hit = disc > 0
    t = b - np.sqrt(np.where(hit, disc, 0))
    n = (rays * t[..., None] - CENTER) / RADIUS
    return n, hit, np.sum(-rays * n, axis=-1)


def faces(n):
    axis = np.argmax(np.abs(n), axis=-1)
    value = np.take_along_axis(n, axis[..., None], axis=-1)[..., 0]
    return axis * 2 + (value < 0)


parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument("folder")
parser.add_argument("scene")
parser.add_argument("--crop")
args = parser.parse_args()
n, hit, facing = normals()
face = faces(n)
# Pairs well inside the sphere's outline (the normal within 72.5 degrees of the way to the camera), so that the
# outline's pixels do not count, and bright enough that a change of a share means something: at least 5 % of the
# sphere's mean red with the switch at 0.
inner = hit & (facing > 0.3)
inner &= hdr(args.folder, args.scene, "s0") > 0.05 * hdr(args.folder, args.scene, "s0")[inner].mean()
pairs = []
for dy, dx in ((0, 1), (1, 0)):
    a = (slice(0, SIZE - dy), slice(0, SIZE - dx))
    b = (slice(dy, SIZE), slice(dx, SIZE))
    pairs.append((a, b, inner[a] & inner[b], face[a] != face[b]))
growth = []
for label in ("s0", "s1"):
    h, p = hdr(args.folder, args.scene, label), png(args.folder, args.scene, label)
    line_share = line_level = rest_share = rest_level = 0.0
    for a, b, ok, across in pairs:
        share = np.abs(h[a] - h[b]) / np.maximum((h[a] + h[b]) / 2, 1e-9)
        level = np.abs(p[a] - p[b])
        line_share = max(line_share, share[ok & across].max())
        line_level = max(line_level, level[ok & across].max())
        rest_share = max(rest_share, share[ok & ~across].max())
        rest_level = max(rest_level, level[ok & ~across].max())
    print(f"{args.scene} {label}: largest change on a face line {100 * line_share:.1f} % ({line_level:.0f} levels), "
          f"elsewhere {100 * rest_share:.1f} % ({rest_level:.0f} levels); sphere red mean {h[inner].mean():.4f}, "
          f"8-bit mean {p[inner].mean():.1f}")
    growth.append(h)
h0, h1 = growth
worst = (0.0, None)
for a, b, ok, across in pairs:
    d0 = np.abs(h0[a] - h0[b]) / np.maximum((h0[a] + h0[b]) / 2, 1e-9)
    d1 = np.abs(h1[a] - h1[b]) / np.maximum((h1[a] + h1[b]) / 2, 1e-9)
    g = np.where(ok & across, d1 - d0, -1)
    i = np.unravel_index(np.argmax(g), g.shape)
    if g[i] > worst[0]:
        worst = (g[i], (int(i[1]), int(i[0])))
print(f"{args.scene}: largest growth of a face-line pair's change from switch 0 to 1: {100 * worst[0]:.1f} points of the "
      f"pair's mean, at pixel (x, y) {worst[1]}")
change = 100 * (h1[inner] / np.maximum(h0[inner], 1e-9) - 1)
print(f"{args.scene}: per-pixel change of red on the sphere, percentiles 1/50/99: {np.percentile(change, 1):+.1f} / "
      f"{np.percentile(change, 50):+.1f} / {np.percentile(change, 99):+.1f} %")
if args.crop:
    folder = Path(args.folder)
    # The +x/+z face line on the middle row lies near x = 0.354, z = -1.046 m: pixel column 128 + 128 * 0.354 /
    # (1.046 * tan 30) = 203.
    crop = "96x96+155+80"
    files = [str(folder / f"take2-{args.scene}-{label}.png") for label in ("s0", "s1")]
    diff = str(folder / f"take2-{args.scene}-diff.png")
    subprocess.run(["magick", *files, "-alpha", "off", "-compose", "difference", "-composite", "-evaluate", "multiply",
                    "16", diff], check=True)
    subprocess.run(["magick", *files, diff, "-alpha", "off", "-crop", crop, "+repage", "-filter", "point", "-resize",
                    "300%", "-bordercolor", "white", "-border", "4", "+append", args.crop], check=True)
