# boil.py <first> <last> <film>...: the boil of a film's frames first to last, over y 200-680 (half resolution): the
# RMS and the mean 99th percentile, over frames, of each pixel's deviation from its own centred 61-frame mean, in levels.
import subprocess, sys, numpy as np
def load(path, first, last):
    p = subprocess.Popen(['ffmpeg', '-v', 'error', '-i', path, '-f', 'rawvideo', '-pix_fmt', 'rgb24', '-'], stdout=subprocess.PIPE)
    out = []; i = 0
    while True:
        b = p.stdout.read(1280 * 720 * 3)
        if len(b) < 1280 * 720 * 3: break
        if first - 30 <= i <= last + 30:
            f = np.frombuffer(b, np.uint8).reshape(720, 1280, 3)[200:680:2, ::2].astype(np.float32) @ np.array([.2126, .7152, .0722], np.float32)
            out.append(f)
        i += 1
    return np.array(out)
first, last = int(sys.argv[1]), int(sys.argv[2])
for path in sys.argv[3:]:
    a = load(path, first, last); k = 61
    c = np.cumsum(np.pad(a, ((k // 2 + 1, k // 2), (0, 0), (0, 0)), mode='edge'), 0); m = (c[k:] - c[:-k]) / k
    d = (a - m)[30:-30]
    print(f"{path.split('/')[-1]:28s} rms {np.sqrt((d ** 2).mean()):.3f}  p99 {np.percentile(np.abs(d).reshape(len(d), -1), 99, axis=1).mean():.2f}")
