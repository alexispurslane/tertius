import sys, numpy as np
from PIL import Image
a = np.fromfile(sys.argv[1], dtype=np.float32).reshape(-1, 4)
w = int(a[:, 3].max()); a = a[: (a.shape[0] // w) * w].reshape(-1, w, 4)[:477]
code = a[..., 2]
for c in range(0, 8):
    print(c, int((np.round(code) == c).sum()))
cols = {0:(0,0,0),1:(128,128,128),2:(255,0,0),3:(128,0,0),4:(0,255,0),5:(0,128,0),6:(0,0,255),7:(0,0,128)}
img = np.zeros(code.shape + (3,), np.uint8)
for c, col in cols.items(): img[np.round(code) == c] = col
Image.fromarray(img).save(sys.argv[2])
