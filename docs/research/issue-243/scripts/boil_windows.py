# The slow boil of boil.py ("local", minus the frame's level) over successive windows of a long take:
# boil_windows.py <video> <crop w:h:x:y> [window, 150] [first frame, 90]. The take of #219 measures one window of 150
# frames after frame 90; its result wanders by about 0.05 from window to window, so this prints every window, their
# mean and the standard error of the mean.
import sys, subprocess, numpy as np
f, crop = sys.argv[1], sys.argv[2]
W = int(sys.argv[3]) if len(sys.argv) > 3 else 150
S = int(sys.argv[4]) if len(sys.argv) > 4 else 90
w, h, x, y = map(int, crop.split(':'))
raw = subprocess.run(['ffmpeg', '-v', 'error', '-i', f, '-vf', f'crop={crop},format=gray', '-f', 'rawvideo', '-'], capture_output=True).stdout
v = np.frombuffer(raw, np.uint8).reshape(-1, h, w).astype(float)
b = 48
boils = []
for start in range(S, len(v) - W + 1, W):
    m = v[start:start + W, :h // b * b, :w // b * b].reshape(W, h // b, b, w // b, b).mean(axis=(2, 4))
    d = m - m.mean(axis=(1, 2), keepdims=True)
    boils.append((d - d.mean(0)).std(0).mean())
boils = np.array(boils)
print(' '.join('%.3f' % x for x in boils))
print('windows %d, mean %.3f, standard error %.3f' % (len(boils), boils.mean(), boils.std(ddof=1) / np.sqrt(len(boils))))
