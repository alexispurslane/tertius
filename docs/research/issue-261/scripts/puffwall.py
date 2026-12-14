# The scene radiance of the puff's core and of the wall beside it, from the films' 8-bit frames: sRGB decode, the
# inverse of the ACES fit (tonemap.glsl), then the frame's exposure undone.
import sys, json, numpy as np
from PIL import Image
S = sys.argv[1]
In = np.array([[0.59719,0.35458,0.04823],[0.07600,0.90834,0.01566],[0.02840,0.13383,0.83777]])
Out = np.array([[1.60475,-0.53108,-0.07367],[-0.10208,1.10813,-0.00605],[-0.00327,-0.07276,1.07602]])
def fit(v): return (v*(v+0.0245786)-0.000090537)/(v*(0.983729*v+0.4329510)+0.238081)
def unfit(y):
    lo=np.zeros_like(y); hi=np.full_like(y,1e4)
    for _ in range(80):
        m=(lo+hi)/2; up=fit(m)<y; lo=np.where(up,m,lo); hi=np.where(up,hi,m)
    return (lo+hi)/2
def decode(c):
    c=c/255.0
    return np.where(c<=0.04045,c/12.92,((c+0.055)/1.055)**2.4)
def scene(px):  # px: N x 3 codes
    ldr=decode(px.astype(np.float64))
    v=np.clip(ldr@np.linalg.inv(Out).T,1e-6,0.99)
    return unfit(v)@np.linalg.inv(In).T
lum=np.array([0.2126,0.7152,0.0722])
regions={"window":{"puff":(845,472,860,488),"wall":(805,470,830,490)},
         "near":{"puff":(713,187,793,267),"wall":(567,210,620,260)}}
for view,regs in regions.items():
    for tree in ("main","branch"):
        stops={e["capture"]:e["stops"] for e in json.load(open(f"{S}/film-{tree}/exposure.json"))}
        vals={k:[] for k in regs}; sat={k:0 for k in regs}; n={k:0 for k in regs}
        for i in range(60,180):
            name=f"{view}-{i:06d}"
            im=np.asarray(Image.open(f"{S}/film-{tree}/{name}.png").convert("RGB"))
            for k,(x0,y0,x1,y1) in regs.items():
                px=im[y0:y1,x0:x1].reshape(-1,3)
                sat[k]+=int((px.max(axis=1)>=250).sum()); n[k]+=len(px)
                vals[k].append((scene(px)@lum).mean()/2**stops[name])
        p=np.mean(vals["puff"]); w=np.mean(vals["wall"])
        print(f"{view:6} {tree:6} puff {p:.4f} wall {w:.4f} ratio {p/w:.2f}  puff codes>=250 {sat['puff']/n['puff']:.1%}")
