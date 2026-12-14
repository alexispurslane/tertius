import subprocess, os, numpy as np
W = ((0, 5), (5, 10), (10, 15), (15, 30), (30, 60), (60, 120), (120, 180))
def strips(film, start):
    cache = film + f".strips{start}.npy"
    if os.path.exists(cache): return np.load(cache)
    p = subprocess.Popen(['ffmpeg', '-v', 'error', '-i', film, '-f', 'rawvideo', '-pix_fmt', 'rgb24', '-'], stdout=subprocess.PIPE)
    w = np.array([0.2126, 0.7152, 0.0722], np.float32); rows = []; i = 0
    while True:
        b = p.stdout.read(1280 * 720 * 3)
        if len(b) < 1280 * 720 * 3: break
        if start - 60 <= i < start + 240:
            f = np.frombuffer(b, np.uint8).reshape(720, 1280, 3)[380:600].astype(np.float32) @ w
            rows.append(f.mean(0))
        i += 1
    a = np.array(rows); np.save(cache, a); return a
