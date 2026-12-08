"""leakmap.py <runsdir> <out.png> <name>...: gray d.a (log), pixels above exact + 0.1 in red, start blocked in blue."""
import sys, zlib, struct, numpy as np
D, out, names = sys.argv[1], sys.argv[2], sys.argv[3:]
def load(n):
    b = open(f"{D}/{n}.frame.f32", "rb").read(); W, H = struct.unpack("ii", b[:8])
    a = np.frombuffer(b[8:], np.float32).reshape(H, W, 2); return a[..., 0], a[..., 1]
ex, _ = load("F_exact"); ims = []
for n in names:
    da, bl = load(n)
    g = np.clip((np.log10(np.clip(np.nan_to_num(da, nan=1.0), 1e-6, 1)) - np.log10(0.003)) / -np.log10(0.003), 0, 1)
    rgb = np.stack([g, g, g], -1); rgb[(da - ex) > 0.1] = [1, 0, 0]; rgb[bl > 0] = [0, 0.3, 1]
    hot = (da - ex) > 0.1; ys, xs = np.nonzero(hot)
    print(n, "leak pixels", hot.sum(), "rows", np.percentile(ys, [10, 50, 90]) if len(ys) else "-", "cols", np.percentile(xs, [10, 50, 90]) if len(xs) else "-")
    ims.append(rgb)
gap = np.ones((ims[0].shape[0], 8, 3)); row = np.concatenate(sum([[im, gap] for im in ims], [])[:-1], 1)
px = (row * 255 + 0.5).astype(np.uint8); H, W, _ = px.shape
raw = b"".join(b"\x00" + px[y].tobytes() for y in range(H))
def chunk(t, d): return struct.pack(">I", len(d)) + t + d + struct.pack(">I", zlib.crc32(t + d) & 0xffffffff)
open(out, "wb").write(b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", struct.pack(">IIBBBBB", W, H, 8, 2, 0, 0, 0)) + chunk(b"IDAT", zlib.compress(raw, 9)) + chunk(b"IEND", b""))
