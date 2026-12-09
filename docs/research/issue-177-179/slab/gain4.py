# gain4.py <out>: walk frame 163's shadow, main | slab, at 1x (top) and 4x gain (bottom), 2x size.
import sys, numpy as np
from PIL import Image
S = sys.argv[0].rsplit('/', 1)[0] + '/ds'
x0, y0, x1, y1 = 452, 573, 772, 720
rows = []
for gain in (False, True):
    row = []
    for tag in ('main', 's16'):
        im = np.asarray(Image.open(f'{S}/{tag}-walk.png').convert('RGB')).astype(float)[y0:y1, x0:x1]
        if gain: im = np.clip((im - 15) * 4, 0, 255)
        row += [im, np.full((y1 - y0, 6, 3), 255.0)]
    rows += [np.hstack(row[:-1]), np.full((6, 2 * (x1 - x0) + 6, 3), 255.0)]
img = np.vstack(rows[:-1]).astype(np.uint8)
Image.fromarray(img).resize((img.shape[1] * 2, img.shape[0] * 2), Image.NEAREST).save(sys.argv[1])
