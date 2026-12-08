"""viz.py <runsdir> <out.png> <cols> <name>...: per-pixel d.a (log 0.003..1), 2x upscaled, in a grid.
Red = real leak (d.a > exact + 0.1 and > truth + 0.1), orange = leak against exact only, blue = blocked start, yellow = every front corner closed, magenta = dark speck."""
import sys, zlib, struct, numpy as np
D, out, cols, names = sys.argv[1], sys.argv[2], int(sys.argv[3]), sys.argv[4:]
def frame(n):
    b = open(f"{D}/{n}.frame.f32", "rb").read(); W, H = struct.unpack("ii", b[:8])
    a = np.frombuffer(b[8:], np.float32).reshape(H, W, 2); return a[..., 0].astype(float), a[..., 1].astype(int)
def darkspecks(da, thr=0.05):
    H, W = da.shape; P = np.pad(da, 1, constant_values=np.nan)
    st = np.stack([P[1 + dy:H + 1 + dy, 1 + dx:W + 1 + dx] for dy in (-1, 0, 1) for dx in (-1, 0, 1)], 0)
    return (da - np.nanmedian(st, 0)) < -thr
ex, _ = frame("F_exact"); tr, _ = frame("F_truth"); ims = []
for n in names:
    plain = n.startswith("plain:"); n = n.split(":")[-1]
    da, bl = frame(n)
    g = np.clip((np.log10(np.clip(np.nan_to_num(da, nan=1.0), 1e-6, 1)) - np.log10(0.003)) / -np.log10(0.003), 0, 1)
    rgb = np.stack([g, g, g], -1)
    if not plain and "exact" not in n and "truth" not in n:
        rgb[darkspecks(da)] = [1, 0, 1]; rgb[(bl & 2) > 0] = [1, 0.85, 0]; rgb[(bl & 1) > 0] = [0, 0.3, 1]; rgb[(da - ex) > 0.1] = [1, 0.55, 0]; rgb[((da - ex) > 0.1) & ((da - tr) > 0.1)] = [1, 0, 0]
    ims.append(np.kron(rgb, np.ones((2, 2, 1))))
H, W, _ = ims[0].shape; gap = 8; rows = (len(ims) + cols - 1) // cols
canvas = np.ones((rows * H + (rows - 1) * gap, cols * W + (cols - 1) * gap, 3))
for i, im in enumerate(ims):
    r, c = divmod(i, cols); canvas[r * (H + gap):r * (H + gap) + H, c * (W + gap):c * (W + gap) + W] = im
px = (canvas * 255 + 0.5).astype(np.uint8); H, W, _ = px.shape
raw = b"".join(b"\x00" + px[y].tobytes() for y in range(H))
def chunk(t, d): return struct.pack(">I", len(d)) + t + d + struct.pack(">I", zlib.crc32(t + d) & 0xffffffff)
open(out, "wb").write(b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", struct.pack(">IIBBBBB", W, H, 8, 2, 0, 0, 0)) + chunk(b"IDAT", zlib.compress(raw, 9)) + chunk(b"IEND", b""))
