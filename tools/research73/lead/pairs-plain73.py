"""Tool code of #73: plain before/after pairs of the head's base walk, one per cause above a tenth (no outlines).
usage: pairs-plain73.py <walk folder> <out folder>"""
import sys
from PIL import Image, ImageDraw
walk, out = sys.argv[1:3]
pairs = [("05m-step", 96, 97, "0.5 m grid's z snap, right wall, step +11.1 levels (event 78)"),
         ("1m-step", 30, 31, "1 m grid's z snap, ceiling, step -8.5 levels (event 33)"),
         ("map-lag", 127, 154, "environment map's lag, right wall, fade -28.1 levels (event 3)"),
         ("view", 96, 109, "the view, floor, fade -21.4 levels (event 57)")]
for name, a, b, text in pairs:
    A, B = (Image.open(f"{walk}/cockpit-{f:06d}.png").convert("RGB") for f in (a, b))
    w, h = A.size
    im = Image.new("RGB", (2 * w + 8, h + 40), "black")
    im.paste(A, (0, 0)); im.paste(B, (w + 8, 0))
    d = ImageDraw.Draw(im)
    d.text((8, h + 12), f"frame {a} (tick {1132 + a})", fill="white")
    d.text((w + 16, h + 12), f"frame {b} (tick {1132 + b})", fill="white")
    d.text((w // 2, h + 12), text, fill="white")
    im.save(f"{out}/{name}-{a}-{b}.jpg", quality=90)
    print(f"{out}/{name}-{a}-{b}.jpg")
