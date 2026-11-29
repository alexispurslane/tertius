"""Research tool code of #47: a side view (z, y of the cabin frame) of the path by which the nose lamps' back-side glow
reaches the cabin's left wall in the 1 m grid (tools/replay/trace.py on the 1:41 dump). usage: left_wall_path.py <out.png>"""
import sys
from PIL import Image, ImageDraw, ImageFont
W, H, S = 1100, 620, 120  # pixels, and pixels per meter
Z0, Y0 = -15.6, 1.6        # the view's left edge (z) and top edge (y), in meters
def px(z, y): return (int((z - Z0) * S) + 40, int((Y0 - y) * S) + 40)
img = Image.new("RGB", (W, H), "white"); d = ImageDraw.Draw(img)
try: font = ImageFont.truetype("/System/Library/Fonts/Supplemental/Arial.ttf", 17)
except OSError: font = ImageFont.load_default()
for z in range(-15, -7):  # the 1 m grid's cell borders (cabin z and y are whole meters)
    d.line([px(z, Y0), px(z, -2.5)], fill=(225, 225, 225))
for y in range(-2, 2):
    d.line([px(Z0, y), px(-8.0, y)], fill=(225, 225, 225))
d.line([px(-12.9, -0.5), px(-8.0, -0.5)], fill=(60, 60, 60), width=5)
d.text(px(-11.0, -0.38), "cabin floor, y = -0.5", fill=(60, 60, 60), font=font)
d.line([px(-12.49, -1.0), px(-12.49, 1.2)], fill=(30, 90, 200), width=5)
d.text(px(-12.42, 1.15), "left wall (x -2.3), its 1 m plate", fill=(30, 90, 200), font=font)
lamp = px(-14.51, -1.68); d.ellipse([lamp[0] - 9, lamp[1] - 9, lamp[0] + 9, lamp[1] + 9], fill=(230, 140, 20))
d.text(px(-15.5, -1.9), "nose lamp, back face (glow 26.7)", fill=(200, 110, 0), font=font)
path = [(-14.51, -1.68), (-13.48, -1.48), (-13.48, -1.48), (-12.48, -1.48), (-12.49, -0.51)]
pts = [(-14.51, -1.68), (-13.48, -1.48), (-12.48, -1.48), (-12.49, -0.51)]
for a, b in zip(pts, pts[1:]): d.line([px(*a), px(*b)], fill=(200, 30, 30), width=4)
for p in pts[1:3]:
    q = px(*p); d.ellipse([q[0] - 6, q[1] - 6, q[0] + 6, q[1] + 6], fill=(200, 30, 30))
d.text(px(-13.9, -1.30), "open cells under the floor (no plates), pass 1.00", fill=(200, 30, 30), font=font)
q = px(-12.49, -0.51); d.ellipse([q[0] - 7, q[1] - 7, q[0] + 7, q[1] + 7], outline=(30, 90, 200), width=3)
d.text(px(-12.40, -0.75), "the plate's place: y -0.51, 1 cm under the floor's plane", fill=(30, 90, 200), font=font)
d.text((40, H - 40), "Side view of the cabin frame, z to the right (the nose at the left), y up; gray lines are the 1 m grid's cells.", fill=(0, 0, 0), font=font)
img.save(sys.argv[1])
