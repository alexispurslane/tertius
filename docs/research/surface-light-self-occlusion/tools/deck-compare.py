"""Research tool (issue #49): compares two deck stills of tools/deck.sh in scene-linear light (frame.hdr, RGBA32F at the
render size, 16:9). Prints the frame's mean luminance change, the 8 x 4 tile with the largest change of mean luminance,
the bottom tile row (the near floor), and the 1st, 50th and 99th percentiles of the per-pixel luminance change over the
pixels brighter than 1% of the frame mean. With --image, writes the absolute difference of the display PNGs (c.png)
times 16.
usage: deck-compare.py <before folder> <after folder> [--image <out.png>]"""
import argparse
import subprocess
from pathlib import Path

import numpy as np


def luminance(folder):
    a = np.fromfile(Path(folder) / "frame.hdr", dtype=np.float32)
    n = a.size // 4
    w = int(round((n * 16 / 9) ** 0.5))
    rgb = a.reshape(n // w, w, 4)[..., :3].astype(np.float64)
    return rgb @ np.array([0.2126, 0.7152, 0.0722])


parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument("before")
parser.add_argument("after")
parser.add_argument("--image")
args = parser.parse_args()
a, b = luminance(args.before), luminance(args.after)
h, w = a.shape
print(f"{w} x {h}: frame mean luminance {a.mean():.5f} -> {b.mean():.5f} ({100 * (b.mean() / a.mean() - 1):+.3f} %)")
tiles = []
for ty in range(4):
    for tx in range(8):
        ta = a[ty * h // 4:(ty + 1) * h // 4, tx * w // 8:(tx + 1) * w // 8].mean()
        tb = b[ty * h // 4:(ty + 1) * h // 4, tx * w // 8:(tx + 1) * w // 8].mean()
        tiles.append((tb / ta - 1, tx, ty))
tiles.sort(key=lambda t: -abs(t[0]))
for change, tx, ty in tiles[:3]:
    print(f"  tile column {tx} row {ty} of 8 x 4: {100 * change:+.2f} %")
bottom = [t for t in tiles if t[2] == 3]
print("  bottom tile row (near floor): " + " ".join(f"{100 * c:+.2f}" for c, _, _ in sorted(bottom, key=lambda t: t[1])))
lit = a > 0.01 * a.mean()
change = 100 * (b[lit] / a[lit] - 1)
print(f"  per-pixel change, percentiles 1/50/99: {np.percentile(change, 1):+.2f} / {np.percentile(change, 50):+.2f} / "
      f"{np.percentile(change, 99):+.2f} %")
if args.image:
    subprocess.run(["magick", str(Path(args.before) / "c.png"), str(Path(args.after) / "c.png"), "-alpha", "off",
                    "-compose", "difference", "-composite", "-evaluate", "multiply", "16", args.image], check=True)
