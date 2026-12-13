# framecrop.py <out.png> <r255> <frame> <x0,y0,x1,y1> <scale> <label>=<walk dump dir> ...: the walk's HDR frame f<frame>.raw
# of each label side by side at native exposure 0.5331 (Reinhard, gamma 2.2), cropped and scaled by nearest neighbor.
import sys, numpy as np
from PIL import Image, ImageDraw, ImageFont
out, r, f, box, scale = sys.argv[1], sys.argv[2], int(sys.argv[3]), sys.argv[4], int(sys.argv[5])
x0, y0, x1, y1 = map(int, box.split(',')); font = ImageFont.load_default(size=16); ims = []
for arg in sys.argv[6:]:
    lab, d = arg.split('=', 1)
    a = np.nan_to_num(np.fromfile('%s/r%s/f%03d.raw' % (d, r, f), dtype=np.float32).reshape(360, 640, 4)[..., :3]) * 0.5331
    y = (np.clip(a / (1 + a), 0, 1) ** (1 / 2.2) * 255 + .5).astype(np.uint8)[y0:y1, x0:x1]
    im = Image.fromarray(y).resize((y.shape[1] * scale, y.shape[0] * scale), Image.NEAREST)
    t = '%s, walk frame %d' % (lab, f); dr = ImageDraw.Draw(im)
    dr.rectangle([0, 0, dr.textlength(t, font=font) + 8, 21], fill=(0, 0, 0)); dr.text((4, 2), t, fill=(255, 230, 120), font=font); ims.append(im)
w, h = ims[0].size; sheet = Image.new('RGB', (len(ims) * w + 4 * (len(ims) - 1), h), (60, 60, 60))
for i, im in enumerate(ims): sheet.paste(im, (i * (w + 4), 0))
sheet.save(out); print(out, sheet.size)
