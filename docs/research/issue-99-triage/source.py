# source.py <irradiance.txt.source> <out prefix>
# Reads the research dump: per drawn frame, 16 bytes (frame, map) then 6 faces x 32 x 32 RGBA16F of the near map's
# eye-independent light at the irradiance's source level. Recomputes D toward each axis (solid angle x cosine weights),
# the share of the brightest texels in D(+Z), and the change of the 20 texels that change most.
import sys, numpy as np
path, prefix = sys.argv[1:3]
N = 32; rec = 16 + 6 * N * N * 8
raw = open(path, "rb").read()
frames = {}
for k in range(len(raw) // rec):
    chunk = raw[k * rec:(k + 1) * rec]
    frame, mp = np.frombuffer(chunk[:16], dtype="<i8")
    tex = np.frombuffer(chunk[16:], dtype="<f2").astype(np.float32).reshape(6, N, N, 4)
    frames[int(frame)] = tex  # a slot collected twice writes the same bytes
keys = sorted(frames)
first = keys[-180]
# texel directions and solid angles
c = (np.arange(N) + 0.5) / N * 2 - 1
s, t = np.meshgrid(c, c)  # s along columns, t along rows
def dirs(face):
    one = np.ones_like(s)
    return {0: (one, -t, -s), 1: (-one, -t, s), 2: (s, one, t), 3: (s, -one, -t), 4: (s, -t, one), 5: (-s, -t, -one)}[face]
def area(x, y): return np.arctan2(x * y, np.sqrt(x * x + y * y + 1))
e = np.linspace(-1, 1, N + 1)
x0, y0 = np.meshgrid(e[:-1], e[:-1]); x1, y1 = np.meshgrid(e[1:], e[1:])
omega = area(x0, y0) - area(x0, y1) - area(x1, y0) + area(x1, y1)
D = np.stack([np.stack(dirs(f), -1) for f in range(6)])  # 6,N,N,3
D = D / np.linalg.norm(D, axis=-1, keepdims=True)
axes = {"+X": (1,0,0), "-X": (-1,0,0), "+Y": (0,1,0), "-Y": (0,-1,0), "+Z": (0,0,1), "-Z": (0,0,-1)}
W = {a: np.maximum(0, D @ np.array(v, dtype=np.float32)) * omega[None] for a, v in axes.items()}
lumw = np.array([0.2126, 0.7152, 0.0722], dtype=np.float32)
rows = []
prevL = None; prevC = None
out = open(prefix + "-source.txt", "w")
out.write("capture\t" + "\t".join(f"D{a}" for a in axes) + "\ttop1\ttop5\ttop20\tmaxTexel\tchange20share\n")
series = {a: [] for a in axes}
for i, fr in enumerate(keys[-180:]):
    tex = frames[fr]; L = tex[..., :3] @ lumw  # 6,N,N
    vals = {}
    for a in axes:
        w = W[a]; vals[a] = float((w * L).sum() / w.sum()); series[a].append(vals[a])
    contrib = (W["+Z"] * L).ravel(); tot = contrib.sum(); srt = np.sort(contrib)[::-1]
    top = [float(srt[:n].sum() / tot) if tot > 0 else 0 for n in (1, 5, 20)]
    ch = ""
    if prevC is not None:
        d = contrib - prevC; whole = d.sum(); idx = np.argsort(-np.abs(d))[:20]
        ch = f"{d[idx].sum():+.4f}/{whole:+.4f}"
    prevC = contrib
    out.write(f"{i}\t" + "\t".join(f"{vals[a]:.4f}" for a in axes) + f"\t{top[0]:.2f}\t{top[1]:.2f}\t{top[2]:.2f}\t{L.max():.1f}\t{ch}\n")
out.close()
for a in axes:
    v = np.array(series[a]); r = np.abs(v[1:] / v[:-1] - 1); j = r.argmax() + 1
    print(f"D{a}: mean {v.mean():.4f}; largest neighbour step {r.max()*100:.1f}% at capture {j} ({v[j-1]:.4f} -> {v[j]:.4f}); steps over 10%: {(r>0.10).sum()}; median step {np.median(r)*100:.1f}%")
