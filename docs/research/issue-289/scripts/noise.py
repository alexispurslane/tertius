# The probes' noise of a take: noise.py <video> <crop w:h:x:y> [first frame, 30].
# Each pixel's deviation from its own mean over the take's frames from the first frame on, averaged over the crop, as
# a share of the crop's mean level, in 8-bit luma. The frames of one take draw distinct noise; the takes of the five
# seeds (TERTIUS_NOISE_SEED 0, 37, 101, 211, 503) give the spread from one window of draws to the next.
import sys, subprocess, numpy as np
f, crop = sys.argv[1], sys.argv[2]
first = int(sys.argv[3]) if len(sys.argv) > 3 else 30
w, h, x, y = map(int, crop.split(':'))
raw = subprocess.run(['ffmpeg', '-v', 'error', '-i', f, '-vf', f'crop={crop},format=gray', '-f', 'rawvideo', '-'],
                     capture_output=True).stdout
v = np.frombuffer(raw, np.uint8).reshape(-1, h, w).astype(float)[first:]
mean = v.mean(0)
level = mean.mean()
print('frames %d level %.2f noise %.5f' % (len(v), level, np.abs(v - mean).mean() / max(level, 1e-9)))
