"""RESEARCH tool code of #90, never for merge: Per frame k: frame k minus frame k-1 warped onto it by the flow of the same walk (Farneback, as patches73), smoothed
by sigma 1.5% of the height; per box: the signed mean and the mean of |change| (levels of 255, Rec. 709 luminance)."""
import sys, cv2, numpy as np
walks = sys.argv[1].split(',')
boxes = [[int(v) for v in b.split(',')] for b in sys.argv[2].split(';')]
first, last = int(sys.argv[3]), int(sys.argv[4])
def lum(path):
    im = cv2.imread(path)[:, :, ::-1].astype(np.float32)
    return im @ np.array([0.2126, 0.7152, 0.0722], np.float32)
def name(d, k): return f"{d}/cockpit-{k:06d}.png"
for k in range(first, last + 1):
    row = []
    for d in walks:
        a, b = lum(name(d, k - 1)), lum(name(d, k))
        g = lambda im: np.clip(im, 0, 255).astype(np.uint8)
        flow = cv2.calcOpticalFlowFarneback(g(b), g(a), None, 0.5, 4, 21, 3, 5, 1.1, 0)
        h, w = a.shape
        X, Y = np.meshgrid(np.arange(w, dtype=np.float32), np.arange(h, dtype=np.float32))
        warped = cv2.remap(a, X + flow[..., 0], Y + flow[..., 1], cv2.INTER_LINEAR)
        ch = cv2.GaussianBlur(b - warped, (0, 0), 0.015 * h)
        for x0, y0, bw, bh in boxes:
            c = ch[y0:y0 + bh, x0:x0 + bw]
            row += [c.mean(), np.abs(c).mean()]
    print(f'{k:4d} ' + ' '.join(f'{v:7.2f}' for v in row), flush=True)
