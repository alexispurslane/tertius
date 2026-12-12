# Research code (#282). mkvdiff.py <a.mkv> <b.mkv> W H: per frame, the mean absolute difference of the 8-bit RGB values, and the share of pixels whose largest channel difference exceeds 8 levels.
import sys, subprocess, numpy as np
a, b, W, H = sys.argv[1], sys.argv[2], int(sys.argv[3]), int(sys.argv[4])
def frames(p):
    pr = subprocess.Popen(['ffmpeg', '-v', 'error', '-i', p, '-f', 'rawvideo', '-pix_fmt', 'rgb24', '-'], stdout=subprocess.PIPE)
    n = W * H * 3
    while True:
        buf = pr.stdout.read(n)
        if len(buf) < n: break
        yield np.frombuffer(buf, np.uint8).reshape(H, W, 3).astype(np.int16)
means = []; shares = []
for x, y in zip(frames(a), frames(b)):
    d = np.abs(x - y); means.append(d.mean()); shares.append((d.max(-1) > 8).mean())
means = np.array(means); shares = np.array(shares)
print(f'{len(means)} frames: mean |diff| {means.mean():.3f} levels (largest frame {means.max():.3f} at frame {means.argmax()}), pixels over 8 levels {shares.mean()*100:.3f}% (largest {shares.max()*100:.3f}%)')
