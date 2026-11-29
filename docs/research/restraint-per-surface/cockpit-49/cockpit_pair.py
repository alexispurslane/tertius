"""Research tool (issue #42, the #49 fix): compares two cockpit stills (cockpit.png of cockpit-still.json, 1280 x 720,
fixed exposure). The stills hold no scene-linear frame, so it decodes the display PNG's sRGB curve: the values are
tone-mapped light, not scene radiance. Prints the frame mean, the regions of the cockpit cases (cases_table.py of
docs/research/cockpit-helmet-light: x, y, width, height in pixels) and the fraction of pixels that get darker by more
than 1%. With --image, writes the absolute difference of the PNGs times 16.
usage: cockpit_pair.py <before.png> <after.png> [--image <out.png>]"""
import argparse
import subprocess

import numpy as np
from PIL import Image

REGIONS = {"overhead panel": (770, 65, 120, 130), "left wall": (20, 350, 200, 150), "cabin floor": (700, 600, 200, 80),
           "console beside the display": (852, 515, 30, 25), "dark canopy": (1100, 150, 150, 100)}


def linear(path):
    c = np.asarray(Image.open(path).convert("RGB"), dtype=np.float64) / 255
    rgb = np.where(c <= 0.04045, c / 12.92, ((c + 0.055) / 1.055) ** 2.4)
    return rgb @ np.array([0.2126, 0.7152, 0.0722])


parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument("before")
parser.add_argument("after")
parser.add_argument("--image")
args = parser.parse_args()
a, b = linear(args.before), linear(args.after)
print(f"frame mean (decoded sRGB luminance): {a.mean():.5f} -> {b.mean():.5f} ({100 * (b.mean() / a.mean() - 1):+.2f} %)")
for name, (x, y, w, h) in REGIONS.items():
    ra, rb = a[y:y + h, x:x + w].mean(), b[y:y + h, x:x + w].mean()
    print(f"  {name} ({w} x {h} at {x}, {y}): {ra:.5f} -> {rb:.5f} ({100 * (rb / ra - 1):+.2f} %)")
lit = a > 0.01 * a.mean()
change = b[lit] / a[lit] - 1
print(f"  pixels above 1% of the frame mean: {lit.sum()}; darker by more than 1%: {100 * (change < -0.01).mean():.2f} %, "
      f"brighter by more than 1%: {100 * (change > 0.01).mean():.2f} %")
print(f"  per-pixel change, percentiles 1/50/99: {100 * np.percentile(change, 1):+.2f} / "
      f"{100 * np.percentile(change, 50):+.2f} / {100 * np.percentile(change, 99):+.2f} %")
if args.image:
    subprocess.run(["magick", args.before, args.after, "-alpha", "off", "-compose", "difference", "-composite",
                    "-evaluate", "multiply", "16", args.image], check=True)
