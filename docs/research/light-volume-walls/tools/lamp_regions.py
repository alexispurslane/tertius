"""Research tool code of #47 for #59: the region means of the lamp stills (tools/lamps-take.sh). Each region is a box
of 0.3 m by 0.3 m on the shuttle's nose (cabin frame), projected into the still of each distance: inboard of each lamp
(the front face between the lamps) and above each lamp (the side panel). It prints the mean 8-bit sRGB of main, of the
branch and their difference, and writes an annotated sheet per distance.
usage: lamp_regions.py <lamps folder>"""
import sys, math
import numpy as np
from PIL import Image, ImageDraw
folder = sys.argv[1]
W, H, FOV = 1280, 720, math.pi / 3
TARGET = np.array([0, -1.8, -14.5])
STILLS = {"near": (np.array([0, -1.8, -16.0]), "3.992035"), "middle": (np.array([0, -1.6, -18.0]), "4.891924"),
          "far": (np.array([0, -1.4, -22.0]), "6.253291")}
LAMPS = {"port": np.array([-1.35, -1.8, -14.5]), "starboard": np.array([1.35, -1.8, -14.5])}
def rot(axis, a):
    c, s = math.cos(a), math.sin(a)
    return np.array([[1, 0, 0], [0, c, -s], [0, s, c]]) if axis == 0 else np.array([[c, 0, s], [0, 1, 0], [-s, 0, c]])
def project(eye, p):
    look = TARGET - eye; yaw = math.atan2(-look[0], -look[2]); pitch = math.atan2(look[1], math.hypot(look[0], look[2]))
    q = (rot(1, yaw) @ rot(0, pitch)).T @ (p - eye)
    tanY = math.tan(FOV / 2); tanX = tanY * W / H
    return ((q[0] / -q[2] / tanX + 1) / 2 * W, (1 - q[1] / -q[2] / tanY) / 2 * H)
def box(eye, center):
    corners = [project(eye, center + np.array([dx, dy, 0])) for dx in (-0.15, 0.15) for dy in (-0.15, 0.15)]
    xs, ys = [c[0] for c in corners], [c[1] for c in corners]
    return int(min(xs)), int(min(ys)), int(max(xs)), int(max(ys))
for name, (eye, stops) in STILLS.items():
    imgs = {side: Image.open(f"{folder}/{side}-{stops}/{name}.png").convert("RGB") for side in ("main", "branch")}
    sheet = Image.new("RGB", (2 * W + 8, H), "white")
    print(f"== {name}: eye {eye}, exposure {stops} stops on both sides")
    for lamp, at in LAMPS.items():
        inward = -np.sign(at[0])
        for region, center in ((f"{lamp} inboard", at + np.array([inward * 0.6, 0, -0.2])), (f"{lamp} above", at + np.array([0, 0.55, 0.15]))):
            x0, y0, x1, y1 = box(eye, center)
            if x1 < 0 or x0 >= W or y1 < 0 or y0 >= H:
                print(f"  {region}: outside the view"); continue
            x0, y0, x1, y1 = max(x0, 0), max(y0, 0), min(x1, W - 1), min(y1, H - 1)
            m = {s: np.asarray(imgs[s])[y0:y1 + 1, x0:x1 + 1].reshape(-1, 3).mean(0) for s in imgs}
            d = m["branch"] - m["main"]
            print(f"  {region} px ({x0},{y0})-({x1},{y1}): main {np.round(m['main'], 1)}, branch {np.round(m['branch'], 1)}, branch - main {np.round(d, 1)}")
            for k, s in enumerate(("main", "branch")):
                ImageDraw.Draw(imgs[s]).rectangle([x0, y0, x1, y1], outline=(0, 200, 255), width=3)
        for k, s in enumerate(("main", "branch")):
            px = project(eye, at); ImageDraw.Draw(imgs[s]).ellipse([px[0] - 6, px[1] - 6, px[0] + 6, px[1] + 6], outline=(255, 0, 0), width=3)
    sheet.paste(imgs["main"], (0, 0)); sheet.paste(imgs["branch"], (W + 8, 0))
    sheet.resize((sheet.width // 2, sheet.height // 2)).save(f"{folder}/regions-{name}.jpg", quality=88)
