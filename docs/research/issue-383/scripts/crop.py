"""Crop the npz images to the pane's pixels' bounding box and save a sheet: src out scale names..."""
import sys, numpy as np
z = np.load(sys.argv[1]); names = sys.argv[4:]
a = sum(z[n] > 0 for n in names)
ys, xs = np.nonzero(a)
y0, y1, x0, x1 = ys.min(), ys.max() + 1, xs.min(), xs.max() + 1
np.savez(sys.argv[2] + ".npz", **{n: z[n][y0:y1, x0:x1] for n in names})
print(y0, y1, x0, x1)
