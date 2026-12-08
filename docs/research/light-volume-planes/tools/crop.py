"""crop.py <runsdir> <out.png> <x0> <y0> <x1> <y1> <scale> <name>...: plain per-pixel d.a crops (log 0.003..1), side by side; prefix m: to mark leaks/specks as viz.py."""
import sys, zlib, struct, numpy as np
D, out = sys.argv[1], sys.argv[2]; x0, y0, x1, y1, sc = map(int, sys.argv[3:8]); names = sys.argv[8:]
def frame(n):
    b = open(f"{D}/{n}.frame.f32", "rb").read(); W, H = struct.unpack("ii", b[:8])
    a = np.frombuffer(b[8:], np.float32).reshape(H, W, 2); return a[..., 0].astype(float), a[..., 1].astype(int)
def darkspecks(da, thr=0.05):
    H, W = da.shape; P = np.pad(da, 1, constant_values=np.nan)
    st = np.stack([P[1 + dy:H + 1 + dy, 1 + dx:W + 1 + dx] for dy in (-1, 0, 1) for dx in (-1, 0, 1)], 0)
    return (da - np.nanmedian(st, 0)) < -thr
ex, _ = frame("F_exact"); tr, _ = frame("F_truth"); ims = []
for n in names:
    mark = n.startswith("m:"); n = n.split(":")[-1]; da, bl = frame(n)
    g = np.clip((np.log10(np.clip(np.nan_to_num(da, nan=1.0), 1e-6, 1)) - np.log10(0.003)) / -np.log10(0.003), 0, 1)
    rgb = np.stack([g, g, g], -1)
    if mark:
        rgb[darkspecks(da)] = [1, 0, 1]; rgb[(bl & 2) > 0] = [1, 0.85, 0]; rgb[(bl & 1) > 0] = [0, 0.3, 1]; rgb[(da - ex) > 0.1] = [1, 0.55, 0]; rgb[((da - ex) > 0.1) & ((da - tr) > 0.1)] = [1, 0, 0]
    ims.append(np.kron(rgb[y0:y1, x0:x1], np.ones((sc, sc, 1))))
H, W, _ = ims[0].shape; gap = 6
canvas = np.ones((H, len(ims) * W + (len(ims) - 1) * gap, 3))
for i, im in enumerate(ims): canvas[:, i * (W + gap):i * (W + gap) + W] = im
px = (canvas * 255 + 0.5).astype(np.uint8); H, W, _ = px.shape
raw = b"".join(b"\x00" + px[y].tobytes() for y in range(H))
def chunk(t, d): return struct.pack(">I", len(d)) + t + d + struct.pack(">I", zlib.crc32(t + d) & 0xffffffff)
open(out, "wb").write(b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", struct.pack(">IIBBBBB", W, H, 8, 2, 0, 0, 0)) + chunk(b"IDAT", zlib.compress(raw, 9)) + chunk(b"IEND", b""))
