# profile.py <dir> <trace png>: the mean luma across the orbit junction at frame 239, by row offset from the line that
# main's darkest rows fit (x 900..1160), averaged along the line, so that the trace's noise averages out.
import sys, numpy as np
from PIL import Image
d = sys.argv[1]
def luma(p):
    return np.asarray(Image.open(p).convert('RGB'), float) @ np.array([.2126, .7152, .0722])
imgs = {t: f'{d}/{t}-239.png' for t in ('main', 'fix', 'off')}
imgs['trace'] = sys.argv[2]
L = {t: luma(p) for t, p in imgs.items()}
xs = np.arange(900, 1161)
rows = np.array([440 + int(np.argmin(L['main'][440:501, x])) for x in xs])
fit = np.round(np.polyval(np.polyfit(xs, rows, 1), xs)).astype(int)
offs = range(-12, 13)
print('row  ' + ' '.join('%7s' % t for t in L))
prof = {t: np.array([np.mean([l[y + o, x] for x, y in zip(xs, fit)]) for o in offs]) for t, l in L.items()}
for i, o in enumerate(offs):
    print('%+3d  ' % o + ' '.join('%7.1f' % prof[t][i] for t in L))
for t, p in prof.items():
    ref = (p[:3].mean() + p[-3:].mean()) / 2  # rows 10..12 away on either side
    print('%-6s dip below the mean of rows 10-12 away: %.1f (lowest row %+d)' % (t, ref - p[2:-2].min(), list(offs)[2 + int(np.argmin(p[2:-2]))]))
