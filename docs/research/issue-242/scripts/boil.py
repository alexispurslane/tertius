# The ceiling's slow boil: boil.py <video> <crop w:h:x:y> [first frame, 90]. Prints the mean level every 15 frames, then the
# spread over time of the mean of each 48 x 48 px block, after a linear trend (detrended) or the frame's mean level (local)
# is taken out.
import sys, subprocess, numpy as np
f, crop = sys.argv[1], sys.argv[2]; S = int(sys.argv[3]) if len(sys.argv) > 3 else 90
w, h, x, y = map(int, crop.split(':'))
raw = subprocess.run(['ffmpeg', '-v', 'error', '-i', f, '-vf', f'crop={crop},format=gray', '-f', 'rawvideo', '-'], capture_output=True).stdout
v = np.frombuffer(raw, np.uint8).reshape(-1, h, w).astype(float)
print(' '.join('%.1f' % v[i].mean() for i in range(0, len(v), 15)))
b=48; m = v[S:, :h // b * b, :w // b * b].reshape(len(v)-S, h // b, b, w // b, b).mean(axis=(2, 4))
d = m - m.mean(axis=(1,2), keepdims=True)  # remove the global level of each frame
t = np.arange(len(m))[:, None, None]; tc = t - t.mean()
slope = (tc * (m - m.mean(0))).sum(0) / (tc * tc).sum(); r = m - m.mean(0) - slope * tc
print('detrended block boil %.3f, local (minus frame level) %.3f' % (r.std(0).mean(), (d - d.mean(0)).std(0).mean()))
