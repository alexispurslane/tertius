import sys
from PIL import Image, ImageDraw, ImageFont
S, out = sys.argv[1], sys.argv[2]
def load(side):
    return [int(l.split()[3]) for l in open(f"{S}/posts-{side}.txt")]
series = [("main", load("main"), "#f47230"), ("branch", load("branch"), "#257de0")]
Wd, Ht, L, R, T, B = 1200, 520, 90, 120, 70, 70
ymin, ymax = 46, 62
im = Image.new("RGB", (Wd, Ht), "#ffffff")
d = ImageDraw.Draw(im)
try:
    f = ImageFont.truetype("DejaVuSans.ttf", 16); fb = ImageFont.truetype("DejaVuSans-Bold.ttf", 18)
except OSError:
    f = fb = ImageFont.load_default()
X = lambda i: L + i * (Wd - L - R) / 209
Y = lambda v: T + (ymax - v) * (Ht - T - B) / (ymax - ymin)
for v in range(ymin, ymax + 1, 2):
    d.line([(L, Y(v)), (Wd - R, Y(v))], fill="#e6e6e6", width=1)
    d.text((L - 10, Y(v)), str(v), fill="#555555", font=f, anchor="rm")
for i in range(0, 210, 30):
    d.text((X(i), Ht - B + 12), str(i), fill="#555555", font=f, anchor="mt")
d.line([(L, Ht - B), (Wd - R, Ht - B)], fill="#999999", width=1)
for name, ys, c in series:
    d.line([(X(i), Y(v)) for i, v in enumerate(ys)], fill=c, width=2)
    d.text((Wd - R + 8, Y(ys[-1])), name, fill="#222222", font=f, anchor="lm")
    d.ellipse([Wd - R + 2 - 4, Y(ys[-1]) - 4, Wd - R + 2 + 4, Y(ys[-1]) + 4], fill=c)
d.text((L, 20), "Visible height of the nearest post, globe off the axes, camera rising 10 mm per frame", fill="#222222", font=fb)
d.text((L, 44), "pixels of a 2 m post 20 m away; the ground rises round it and snaps back on main", fill="#555555", font=f)
d.text(((L + Wd - R) / 2, Ht - 22), "frame (60 per second)", fill="#555555", font=f, anchor="mm")
lx = Wd - R - 230
for k, (name, _, c) in enumerate(series):
    d.line([(lx + k * 110, T - 8), (lx + k * 110 + 24, T - 8)], fill=c, width=3)
    d.text((lx + k * 110 + 30, T - 8), name, fill="#222222", font=f, anchor="lm")
im.save(out)
