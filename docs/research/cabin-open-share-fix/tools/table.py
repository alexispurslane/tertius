"""table.py <runsdir> label=name ...: the stage 1 table (regions, lobe leaks, whole-frame measures)."""
import sys, struct, numpy as np
D = sys.argv[1]
regs = ["floor_in_front", "floor_left_foot", "floor_right_foot", "left_hull_wall_low", "dark_right_wall", "lit_right_wall", "far_ceiling_over_door"]
truth = [0.070, 0.090, 0.082, 0.217, 0.101, 0.148, 0.214]
def frame(n):
    b = open(f"{D}/{n}.frame.f32", "rb").read(); W, H = struct.unpack("ii", b[:8])
    a = np.frombuffer(b[8:], np.float32).reshape(H, W, 2); return a[..., 0], a[..., 1]
ex, _ = frame("F_exact"); valid = np.isfinite(ex)
print("| Package | Floor in front | Left foot | Right foot | Left hull wall | Dark right wall | Lit right wall | Far ceiling | Lobe excess over exact | Lobes > exact + 0.1 | Up lobe under the roof (z 8.35 m) | Frame: starts blocked | Frame: pixels > exact + 0.1 |")
print("|---|" + "---:|" * 12)
print("| truth | " + " | ".join(f"{t:.3f}" for t in truth) + " | | | 0.256 (exact) | | |")
for arg in sys.argv[2:]:
    label, n = arg.rsplit("=", 1)
    rows = [l.split("\t") for l in open(f"{D}/{n}.regions.tsv")]
    vals = [np.mean([float(r[3]) for r in rows if r[0] == g]) for g in regs]
    lt = open(f"{D}/{n}.lobes.txt").read().split()
    da, bl = frame(n); e = (da - ex)[valid]
    print(f"| {label} | " + " | ".join(f"{x:.3f}" for x in vals) + f" | {float(lt[1]):.4f} | {lt[5]} | {lt[12]} | {100 * bl[valid].mean():.2f}% | {100 * (e > 0.1).mean():.2f}% |")
