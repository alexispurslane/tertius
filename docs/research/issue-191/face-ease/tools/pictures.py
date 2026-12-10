# Tool code (#191): the pictures of the hand-off film.
#   pictures.py <dir> <out.png>    <dir>/{main,now,eased} hold the film's 1280 x 720 pngs
# Frames 62 and 63 of main, now and eased, the near floor at three times the display level.
import sys, glob, numpy as np
from PIL import Image, ImageDraw, ImageFont
H, out = sys.argv[1:]
g = Image.new('RGB', (3 * 600 + 16, 2 * 326 + 8), (20, 20, 20)); d = ImageDraw.Draw(g); f = ImageFont.load_default(18)
for i, (v, n) in enumerate((('main', 'Main'), ('now', 'Now'), ('eased', 'Eased'))):
    fs = sorted(glob.glob(f'{H}/{v}/*.png'))
    for j, k in enumerate((62, 63)):
        a = np.asarray(Image.open(fs[k]).convert('RGB').crop((0, 370, 700, 720)), float)
        im = Image.fromarray(np.clip(a * 3, 0, 255).astype('uint8')).resize((600, 300))
        x, y = i * 608, j * 334; d.text((x + 6, y + 3), f'{n}, frame {k} (levels x3)', fill=(255, 255, 255), font=f); g.paste(im, (x, y + 26))
g.save(out)
