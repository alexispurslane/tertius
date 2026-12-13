# beads.py <dir>: along the orbit junction of frame 239 (the line that main's darkest rows fit, x 900..1160), each
# image's luma at the line, its pixel-to-pixel variation (std of the column-to-column change), and a zoomed sheet.
import sys, numpy as np
from PIL import Image, ImageDraw
d = sys.argv[1]
def luma(p):
    a = np.asarray(Image.open(p).convert('RGB'), float)
    return a @ np.array([.2126, .7152, .0722])
imgs = {t: f'{d}/{t}-239.png' for t in ('main', 'fix', 'off')}
imgs['trace'] = sys.argv[2]
L = {t: luma(p) for t, p in imgs.items()}
x0, x1 = 900, 1160
xs = np.arange(x0, x1 + 1)
rows = np.array([440 + int(np.argmin(L['main'][440:501, x])) for x in xs])
fit = np.round(np.polyval(np.polyfit(xs, rows, 1), xs)).astype(int)
for t, l in L.items():
    line = np.array([l[y - 1:y + 2, x].mean() for x, y in zip(xs, fit)])
    above = np.array([l[y - 10:y - 5, x].mean() for x, y in zip(xs, fit)])
    below = np.array([l[y + 6:y + 11, x].mean() for x, y in zip(xs, fit)])
    dip = (above + below) / 2 - line
    print('%-6s line luma %.1f, dip %.1f, pixel-to-pixel variation %.2f' % (t, line.mean(), dip.mean(), np.diff(line).std()))
cy = int(fit.mean()); box = (x0, cy - 40, x1, cy + 40)
z = 4; w, h = (box[2] - box[0]) * z, (box[3] - box[1]) * z
sheet = Image.new('RGB', (w, 4 * (h + 18)), 'white'); g = ImageDraw.Draw(sheet)
for i, (t, p) in enumerate(imgs.items()):
    im = Image.open(p).convert('RGB').crop(box).resize((w, h), Image.NEAREST)
    sheet.paste(im, (0, i * (h + 18) + 18)); g.text((4, i * (h + 18) + 3), t, fill='black')
sheet.save(f'{d}/junction-zoom.png')
