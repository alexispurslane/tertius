# depth.py <png> <y0> <y1> [x0 x1]: the line depth of #308. For each column from x0 to x1, the luma (0-255) of the
# darkest pixel between rows y0 and y1 (the junction), subtracted from the mean of the rows 6 to 10 pixels above and
# below it. Prints the mean, the 90th percentile and the most, and the darkest row's spread (its standard deviation
# across columns after a straight-line fit, a measure of beads that step along the edge).
import sys
import numpy as np
from PIL import Image
a = np.asarray(Image.open(sys.argv[1]).convert("RGB"), dtype=np.float64)
luma = 0.2126 * a[..., 0] + 0.7152 * a[..., 1] + 0.0722 * a[..., 2]
y0, y1 = int(sys.argv[2]), int(sys.argv[3])
x0, x1 = (int(sys.argv[4]), int(sys.argv[5])) if len(sys.argv) > 5 else (900, 1160)
depths, rows = [], []
for x in range(x0, x1 + 1):
    col = luma[y0:y1 + 1, x]
    y = y0 + int(np.argmin(col))
    near = np.concatenate([luma[y - 10:y - 5, x], luma[y + 6:y + 11, x]])
    depths.append(near.mean() - luma[y, x])
    rows.append(y)
d = np.array(depths)
xs = np.arange(x0, x1 + 1)
fit = np.polyval(np.polyfit(xs, rows, 1), xs)
print("depth mean %.1f p90 %.1f most %.1f; darkest-row wobble %.2f px" % (d.mean(), np.percentile(d, 90), d.max(), np.std(np.array(rows) - fit)))
