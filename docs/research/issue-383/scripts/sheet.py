"""Side-by-side sheet of F*L images from images.npz: name list, one shared scale, a label strip above each."""
import sys, zlib, struct, numpy as np
src, out, scale = sys.argv[1], sys.argv[2], float(sys.argv[3])
names = sys.argv[4:]
z = np.load(src)
tiles = []
for n in names:
    a = z[n] / scale
    a = np.clip(a / (1 + a), 0, 1) ** (1 / 2.2)
    tiles.append(np.pad((a * 255).astype(np.uint8), 4, constant_values=128))
img = np.concatenate(tiles, 1)
h, w = img.shape
raw = b"".join(b"\0" + img[y].tobytes() for y in range(h))
def chunk(t, d): return struct.pack(">I", len(d)) + t + d + struct.pack(">I", zlib.crc32(t + d) & 0xffffffff)
open(out, "wb").write(b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", struct.pack(">IIBBBBB", w, h, 8, 0, 0, 0, 0)) + chunk(b"IDAT", zlib.compress(raw, 6)) + chunk(b"IEND", b""))
print(out, w, h, names)
