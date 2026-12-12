# film_lg.py <film> <top:bottom:left:right> <first> [film_b]: the level and grain of a region of a film, in levels of
# 8-bit luma (ffmpeg's gray). The region is given in shares of the frame's height and width. Over the frames from
# <first> on:
#   level   = the region's mean luma, averaged over the frames.
#   grain   = the mean of |luma - its 5 x 5 box mean| over the region, averaged over the frames, also as a share of level.
#   step    = the mean of |luma(t) - luma(t-1)| over the region, averaged over the frames.
#   flicker = #279's measure: the root mean square of each 15 x 15 block mean's second difference over frames, over
#             sqrt(6), averaged over the blocks, also as a share of level.
# With film_b, also the mean and the 99th percentile of |a - b| over the region, frame by frame, averaged.
import sys, subprocess, json
import numpy as np

def size(path):
    out = subprocess.run(['ffprobe', '-v', 'error', '-select_streams', 'v:0', '-show_entries', 'stream=width,height',
                          '-of', 'json', path], capture_output=True, text=True).stdout
    s = json.loads(out)['streams'][0]
    return s['width'], s['height']

def film(path, t, b, l, r):
    W, H = size(path)
    y0, y1, x0, x1 = int(t * H), int(b * H), int(l * W), int(r * W)
    w, h = x1 - x0, y1 - y0
    raw = subprocess.run(['ffmpeg', '-v', 'error', '-i', path, '-vf', f'crop={w}:{h}:{x0}:{y0},format=gray', '-f',
                          'rawvideo', '-'], capture_output=True).stdout
    return np.frombuffer(raw, np.uint8).reshape(-1, h, w).astype(np.float32)

def box5(a):
    p = np.pad(a, 2, mode='edge')
    c = np.pad(np.cumsum(np.cumsum(p, 0), 1), ((1, 0), (1, 0)))
    return (c[5:, 5:] - c[:-5, 5:] - c[5:, :-5] + c[:-5, :-5]) / 25

path = sys.argv[1]
t, b, l, r = map(float, sys.argv[2].split(':'))
first = int(sys.argv[3])
v = film(path, t, b, l, r)[first:]
level = float(v.mean())
grain = float(np.mean([np.abs(f - box5(f)).mean() for f in v]))
step = float(np.abs(np.diff(v, axis=0)).mean())
n, h, w = v.shape
bl = v[:, :h // 15 * 15, :w // 15 * 15].reshape(n, h // 15, 15, w // 15, 15).mean(axis=(2, 4))
second = bl[2:] - 2 * bl[1:-1] + bl[:-2]
flicker = float(np.sqrt((second ** 2).mean(axis=0)).mean() / np.sqrt(6))
print(f"frames {n} level {level:.2f} grain {grain:.3f} ({grain / level:.4f}) step {step:.3f} "
      f"flicker {flicker:.4f} ({flicker / level:.5f})")
if len(sys.argv) > 4:
    u = film(sys.argv[4], t, b, l, r)[first:]
    k = min(len(u), n)
    d = np.abs(v[:k] - u[:k])
    print(f"against the other film: mean |a - b| {d.mean():.3f}, 99th percentile {np.mean([np.percentile(x, 99) for x in d]):.2f} levels")
