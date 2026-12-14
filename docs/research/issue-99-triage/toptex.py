import sys, numpy as np
path, axis, caps = sys.argv[1], sys.argv[2], [int(x) for x in sys.argv[3:]]
N = 32; rec = 16 + 6 * N * N * 8
raw = open(path, "rb").read(); frames = {}
for k in range(len(raw) // rec):
    ch = raw[k*rec:(k+1)*rec]; fr, mp = np.frombuffer(ch[:16], dtype="<i8")
    frames[int(fr)] = np.frombuffer(ch[16:], dtype="<f2").astype(np.float32).reshape(6, N, N, 4)
keys = sorted(frames)[-180:]
c = (np.arange(N)+0.5)/N*2-1; s, t = np.meshgrid(c, c)
def dirs(f):
    o = np.ones_like(s); return {0:(o,-t,-s),1:(-o,-t,s),2:(s,o,t),3:(s,-o,-t),4:(s,-t,o),5:(-s,-t,-o)}[f]
def area(x,y): return np.arctan2(x*y, np.sqrt(x*x+y*y+1))
e = np.linspace(-1,1,N+1); x0,y0 = np.meshgrid(e[:-1],e[:-1]); x1,y1 = np.meshgrid(e[1:],e[1:])
om = area(x0,y0)-area(x0,y1)-area(x1,y0)+area(x1,y1)
D = np.stack([np.stack(dirs(f),-1) for f in range(6)]); D /= np.linalg.norm(D,axis=-1,keepdims=True)
AX = {"+X": (0, 1), "-X": (0, -1), "+Y": (1, 1), "-Y": (1, -1), "+Z": (2, 1), "-Z": (2, -1)}[axis]
w = np.maximum(0, AX[1] * D[..., AX[0]]) * om[None]
lw = np.array([0.2126,0.7152,0.0722],dtype=np.float32)
for cap in caps:
    tex = frames[keys[cap]]; L = tex[...,:3] @ lw; con = w*L; tot = con.sum()
    idx = np.argsort(-con.ravel())[:8]
    print(f"capture {cap}: D{axis} {tot/w.sum():.4f}; texels above 50: {(L>50).sum()}, above 10: {(L>10).sum()}")
    for i in idx:
        f, r, cc = np.unravel_index(i, L.shape)
        print(f"  face {f} row {r} col {cc}: L {L[f,r,cc]:.1f} rgb {tex[f,r,cc,:3].round(1)} alpha {tex[f,r,cc,3]:.2f} share {con[f,r,cc]/tot:.3f}")
