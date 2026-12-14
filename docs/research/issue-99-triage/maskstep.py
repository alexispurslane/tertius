# maskstep.py <control> <main>: on the pixels whose control and main differ by more than 3 levels in some frame,
# compare each run's neighbour-frame change (levels of 255, Rec. 709 luminance of the 8-bit PNG).
import sys, numpy as np
from PIL import Image
cd, md = sys.argv[1:3]
w = np.array([0.2126, 0.7152, 0.0722], dtype=np.float32)
def lum(p): return np.asarray(Image.open(p).convert("RGB"), dtype=np.float32) @ w
C = np.stack([lum(f"{cd}/c-{i:03d}.png") for i in range(180)]); M = np.stack([lum(f"{md}/c-{i:03d}.png") for i in range(180)])
mask = (np.abs(C - M) > 3).any(axis=0)
print("mask pixels", int(mask.sum()), "share", float(mask.mean()))
dc = np.abs(np.diff(C[:, mask], axis=0)); dm = np.abs(np.diff(M[:, mask], axis=0))
mc = dc.mean(axis=1); mm = dm.mean(axis=1)
sc = np.diff(C[:, mask].mean(axis=1)); sm = np.diff(M[:, mask].mean(axis=1))
print("mean over mask of |frame step|: control %.3f, main %.3f" % (mc.mean(), mm.mean()))
print("largest per-frame mean |step|: control %.2f at %d, main %.2f at %d" % (mc.max(), mc.argmax() + 1, mm.max(), mm.argmax() + 1))
print("largest step of the mask's mean level: control %.2f at %d, main %.2f at %d" % (np.abs(sc).max(), np.abs(sc).argmax() + 1, np.abs(sm).max(), np.abs(sm).argmax() + 1))
print("p99.9 of per-pixel |step|: control %.1f, main %.1f" % (np.percentile(dc, 99.9), np.percentile(dm, 99.9)))
ex = mc - mm
print("frames where the control's mean |step| exceeds main's by >0.5 level:", [int(i + 1) for i in np.nonzero(ex > 0.5)[0]])
print("largest excess %.2f at %d" % (ex.max(), ex.argmax() + 1))
