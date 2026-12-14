# lib377.py: reads a film of 1280 x 720 into caches beside it, for the 300 frames from 60 before the turn at `start`.
#   strips(film, start): per frame, the mean display level (luma, 0 to 255) of each column over the rows y 380-600.
#   blocks(film, start): per frame, the mean display level of each block of 8 x 8 pixels, 90 rows by 160 columns.
import subprocess, os, numpy as np
W = ((0, 5), (5, 10), (10, 15), (15, 30), (30, 60), (60, 120), (120, 180))
LUMA = np.array([0.2126, 0.7152, 0.0722], np.float32)

def _read(film, start):
    s, b = film + f".strips{start}.npy", film + f".blocks{start}.npy"
    if os.path.exists(s) and os.path.exists(b):
        return np.load(s), np.load(b)
    p = subprocess.Popen(['ffmpeg', '-v', 'error', '-i', film, '-f', 'rawvideo', '-pix_fmt', 'rgb24', '-'], stdout=subprocess.PIPE)
    rows, blk, i = [], [], 0
    while True:
        raw = p.stdout.read(1280 * 720 * 3)
        if len(raw) < 1280 * 720 * 3:
            break
        if start - 60 <= i < start + 240:
            f = np.frombuffer(raw, np.uint8).reshape(720, 1280, 3).astype(np.float32) @ LUMA
            rows.append(f[380:600].mean(0))
            blk.append(f.reshape(90, 8, 160, 8).mean((1, 3)))
        i += 1
    a, c = np.array(rows), np.array(blk, np.float32)
    np.save(s, a); np.save(b, c)
    return a, c

def strips(film, start=1140):
    return _read(film, start)[0]

def blocks(film, start=1140):
    return _read(film, start)[1]
