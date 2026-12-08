"""frame.py <runsdir> <out.png> <name>...: whole-frame d.a stats against the exact reader, and a side-by-side gray image."""
import sys, zlib, struct, numpy as np
D, out, names = sys.argv[1], sys.argv[2], sys.argv[3:]
def load(n):
    b = open(f"{D}/{n}.frame.f32", "rb").read(); W, H = struct.unpack("ii", b[:8])
    a = np.frombuffer(b[8:], np.float32).reshape(H, W, 2); return a[..., 0], a[..., 1]
ex, _ = load("F_exact"); valid = np.isfinite(ex)
print("| run | mean d.a | blocked share | pixels > exact + 0.1 | mean excess over exact | mean shortfall |")
imgs = []
for n in names:
    da, bl = load(n); e = (da - ex)[valid]
    print(f"| {n} | {np.nanmean(da[valid]):.4f} | {bl[valid].mean():.4f} | {(e > 0.1).mean():.4f} | {np.maximum(e, 0).mean():.4f} | {np.maximum(-e, 0).mean():.4f} |")
    g = np.where(np.isfinite(da), np.clip(da, 0, 1) ** (1 / 2.2), 0.0)
    imgs.append(g)
gap = np.ones((imgs[0].shape[0], 6)); row = np.concatenate(sum([[im, gap] for im in imgs], [])[:-1], 1)
px = (row * 255 + 0.5).astype(np.uint8); H, W = px.shape
raw = b"".join(b"\x00" + px[y].tobytes() for y in range(H))
def chunk(t, d): return struct.pack(">I", len(d)) + t + d + struct.pack(">I", zlib.crc32(t + d) & 0xffffffff)
open(out, "wb").write(b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", struct.pack(">IIBBBBB", W, H, 8, 0, 0, 0, 0)) + chunk(b"IDAT", zlib.compress(raw, 9)) + chunk(b"IEND", b""))
