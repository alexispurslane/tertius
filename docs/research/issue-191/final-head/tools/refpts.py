# Tool code (#191, criterion 3): the map captured at points of a floor row, and the field, from reference-readout's modes 7, 3
# and 4 with the finer code (reference-fine.py).   refpts.py <ref dir> <scene> <x0> <y1> <band> [points...]
# band = the index of the environment map. CENTER = the code's middle in stops for the points, as reference-fine.py got it.
# The output's dither spreads each code over its neighbors, so the mean of the 8-bit codes is decoded, not their median.
import os, sys, numpy as np
from PIL import Image
HERE = os.path.dirname(os.path.abspath(__file__))
sys.path[:0] = [HERE, HERE + '/../../../issue-189/tools']
import readout as R
def codes(p): return np.asarray(Image.open(p).convert('RGB'), dtype=np.float64) / 255
def dec(rgb): return R.inverse_fit(R.srgb_to_linear(rgb) @ np.linalg.inv(R.A_OUT).T) @ np.linalg.inv(R.A_IN).T
F = lambda v, c=3.0: 2 ** ((v - 0.5) * 4 + c)
CENTER = float(os.environ.get('CENTER', 3))
if __name__ == '__main__':
    d, scene, x0, y1, band = sys.argv[1], sys.argv[2], float(sys.argv[3]), float(sys.argv[4]), int(sys.argv[5])
    m3, m4 = codes(f'{d}/{scene}-m3.png'), codes(f'{d}/{scene}-m4.png')
    h, w = m3.shape[:2]; cols = slice(int(x0 * w) - 8, int(x0 * w) + 8)
    bins = {}
    for y in range(h - 1, int(y1 * h), -1):
        a = dec(m3[y, cols].mean(0)); p = (dec(m4[y, cols].mean(0)) - 0.5) * 64
        bins.setdefault(round(a[2] * 32 * 4) / 4, []).append((F(a[0]), F(a[1]), *p))
    for b in sorted(bins):
        if b <= 12:
            q = np.median(np.array(bins[b]), axis=0)
            print(f'{b:5.2f} field {q[0]:.3f} map at eye {q[1]:.3f} place {q[2]:.2f} {q[3]:.2f} {q[4]:.2f} rows {len(bins[b])}')
    for k in sys.argv[6:]:
        r = codes(f'{d}/{scene}-{k}.png'); sl = r[:, int(w * band / 4) + 6:int(w * (band + 1) / 4) - 6]
        v = dec(sl.reshape(-1, 3)); ok = np.abs(v[:, 2] - 0.5) < 0.03
        m = dec(sl.reshape(-1, 3)[ok].mean(0))
        print(k, f'map at point {F(m[0], CENTER):.3f}  field at point {F(m[1], CENTER):.3f}  px {ok.sum()}  check {m[2]:.3f}')
