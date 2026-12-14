# cmpfilm.py <a.mkv> <b.mkv>: compares two films of the same script frame by frame, in display levels of 255 (luma):
# the frames, how many frames differ at all, the largest difference of one pixel, the mean size of the difference over
# all pixels and frames, the largest share of a frame's pixels that differ by more than 1 level, and the largest
# difference of the two films' frame means. Then the frame means' largest difference by blocks of 60 frames.
import subprocess, sys, numpy as np
def size(path):
    out = subprocess.run(['ffprobe', '-v', 'error', '-select_streams', 'v:0', '-show_entries', 'stream=width,height', '-of', 'csv=p=0', path], capture_output=True, text=True).stdout.strip().split(',')
    return int(out[0]), int(out[1])
def frames(path, w, h):
    p = subprocess.Popen(['ffmpeg', '-v', 'error', '-i', path, '-f', 'rawvideo', '-pix_fmt', 'rgb24', '-'], stdout=subprocess.PIPE)
    while True:
        b = p.stdout.read(w * h * 3)
        if len(b) < w * h * 3:
            return
        yield np.frombuffer(b, np.uint8).reshape(h, w, 3).astype(np.float32) @ np.array([.2126, .7152, .0722], np.float32)
a, b = sys.argv[1], sys.argv[2]
w, h = size(a)
assert size(b) == (w, h)
n = differ = 0; worst = 0.0; total = 0.0; share = 0.0; means = []
for x, y in zip(frames(a, w, h), frames(b, w, h)):
    d = np.abs(x - y)
    n += 1; differ += d.max() > 0; worst = max(worst, float(d.max())); total += float(d.mean())
    share = max(share, float((d > 1).mean())); means.append(float(x.mean() - y.mean()))
means = np.array(means)
print(f"{a.split('/')[-1]} against {b.split('/')[-1]}: {n} frames, {differ} differ, largest pixel difference {worst:.1f}, mean size {total / max(n, 1):.4f}, largest share over 1 level {100 * share:.3f} %, largest difference of frame means {np.abs(means).max():.4f}")
print("  frame means' largest difference by blocks of 60 frames: " + " ".join(f"{np.abs(means[i:i + 60]).max():.3f}" for i in range(0, n, 60)))
