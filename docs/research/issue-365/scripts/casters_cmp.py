# casters_cmp.py <main.f32> <branch.f32> <out prefix>: per sun, the direct light's pixels whose shadow state flips and
# whose light changes by more than 5 % of the lit level, between two trees; writes main|branch|difference PNGs.
import sys, numpy as np, zlib, struct
W, H = 960, 540
a = np.fromfile(sys.argv[1], np.float32).reshape(-1, H, W, 4)[..., 1]
b = np.fromfile(sys.argv[2], np.float32).reshape(-1, H, W, 4)[..., 1]
def png(path, img):
    img = np.ascontiguousarray(img.astype(np.uint8)); h, w = img.shape
    raw = b''.join(b'\0' + img[y].tobytes() for y in range(h))
    def chunk(t, d): return struct.pack('>I', len(d)) + t + d + struct.pack('>I', zlib.crc32(t + d) & 0xffffffff)
    open(path, 'wb').write(b'\x89PNG\r\n\x1a\n' + chunk(b'IHDR', struct.pack('>IIBBBBB', w, h, 8, 0, 0, 0, 0)) + chunk(b'IDAT', zlib.compress(raw, 6)) + chunk(b'IEND', b''))
for i, sun in enumerate([8, 25, 50, 80]):
    x, y = a[i], b[i]
    lit = np.percentile(np.maximum(x, y), 95)
    flips = ((x < 0.5 * lit) != (y < 0.5 * lit)).mean() * 100
    moved = (np.abs(x - y) > 0.05 * lit).mean() * 100
    print(f'sun {sun} deg: lit level {lit:.4f}, shadow state flips on {flips:.3f} % of pixels, light changed by >5 % on {moved:.3f} %, largest change {np.abs(x - y).max() / lit:.3f} of lit')
    scale = lambda im: np.clip(im / lit * 200, 0, 255)
    diff = np.clip(128 + (y - x) / lit * 1280, 0, 255)
    png(f'{sys.argv[3]}-sun{sun}.png', np.hstack([scale(x), scale(y), diff]))
