"""stats.py <runsdir> label=name ...: regions; frame leak pixels against the exact reader and the ray-count truth;
blocked starts, closed pixels, zero reads and specks. Truth comes from F_truth (1,024 cosine rays per pixel)."""
import sys, struct, os, numpy as np
D = sys.argv[1]
regs = ["floor_in_front", "floor_left_foot", "floor_right_foot", "left_hull_wall_low", "dark_right_wall", "lit_right_wall", "far_ceiling_over_door"]
truth = [0.070, 0.090, 0.082, 0.217, 0.101, 0.148, 0.214]
def frame(n):
    b = open(f"{D}/{n}.frame.f32", "rb").read(); W, H = struct.unpack("ii", b[:8])
    a = np.frombuffer(b[8:], np.float32).reshape(H, W, 2); return a[..., 0].astype(float), a[..., 1].astype(int)
def specks(da, thr=0.05):
    H, W = da.shape; P = np.pad(da, 1, constant_values=np.nan)
    st = np.stack([P[1 + dy:H + 1 + dy, 1 + dx:W + 1 + dx] for dy in (-1, 0, 1) for dx in (-1, 0, 1)], 0)
    med = np.nanmedian(st, 0); diff = da - med; ok = np.isfinite(da)
    return int(((np.abs(diff) > thr) & ok).sum()), int(((diff < -thr) & ok).sum())
ex, _ = frame("F_exact"); valid = np.isfinite(ex); N = valid.sum()
tr = frame("F_truth")[0] if os.path.exists(f"{D}/F_truth.frame.f32") else ex
hdr = ["Variant", "Floor in front", "Left foot", "Right foot", "Left hull wall", "Dark right wall", "Lit right wall", "Far ceiling",
       "Leak px (vs exact)", "Leak %", "Real leak px (vs exact and truth)", "Blocked starts %", "All corners closed %", "Zero reads %", "Specks", "Dark specks"]
print("| " + " | ".join(hdr) + " |"); print("|---|" + "---:|" * (len(hdr) - 1))
print("| truth | " + " | ".join(f"{t:.3f}" for t in truth) + " |" + " |" * 8)
for arg in sys.argv[2:]:
    label, n = arg.rsplit("=", 1) if "=" in arg else (arg, arg)
    rows = [l.split("\t") for l in open(f"{D}/{n}.regions.tsv")]
    vals = [np.mean([float(r[3]) for r in rows if r[0] == g]) for g in regs]
    da, bl = frame(n); e = (da - ex)[valid]; leak = (da - ex > 0.1) & valid; real = leak & (da - tr > 0.1)
    zero = ((da <= 1e-6) & valid).sum(); sa, sd = specks(da)
    print(f"| {label} | " + " | ".join(f"{x:.3f}" for x in vals) + f" | {leak.sum()} | {100 * leak.sum() / N:.3f}% | {real.sum()} | {100 * ((bl[valid] & 1) > 0).mean():.2f}% | {100 * ((bl[valid] & 2) > 0).mean():.2f}% | {100 * zero / N:.2f}% | {sa} | {sd} |")
