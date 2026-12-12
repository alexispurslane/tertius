# widths.py <scratch> <out> [window]: 10-90 % widths of the panel's reflected left edge, per configuration and roughness.
import numpy as np, sys, json
sys.path.insert(0, sys.argv[1]); from png import *
out=sys.argv[2]; WIN=int(sys.argv[3]) if len(sys.argv)>3 else 100
W,H=640,360
g=json.load(open(f'{out}/edge/geometry.json'))['rows']
hs=np.array([r[0] for r in g]); xs=np.array([r[1] for r in g]); ys=np.array([r[2] for r in g])
BANDS={'edge':(1.2,2.0),'contact':(0.02,0.20)}
R=[64,77,97,115,128]
def load(k,r):
    try: return np.fromfile(f'{out}/edge/{k}-{r}.f32',dtype=np.float32).reshape(H,W)
    except FileNotFoundError: return None
def profile(img, band):
    lo,hi=band; y0=int(np.ceil(np.interp(lo,hs,ys))); y1=int(np.floor(np.interp(hi,hs,ys)))
    d=np.arange(-WIN,WIN+0.001,0.25); acc=np.zeros_like(d)
    for y in range(y0,y1+1):
        c=np.interp(y+0.5,ys,xs)   # edge column at the row's middle
        x=c+d-0.5; acc+=np.interp(x,np.arange(W),img[y])
    return d, acc/(y1-y0+1), (y0,y1)
def width(d,p):
    n=int(10/0.25)
    dark=p[:n].mean(); bright=p[-n:].mean(); q=(p-dark)/(bright-dark)
    i50=np.argmin(np.abs(q-0.5))
    i=i50
    while i>0 and q[i]>0.1: i-=1
    d10=np.interp(0.1,[q[i],q[i+1]],[d[i],d[i+1]]) if q[i]<=0.1 else np.nan
    j=i50
    while j<len(q)-1 and q[j]<0.9: j+=1
    d90=np.interp(0.9,[q[j-1],q[j]],[d[j-1],d[j]]) if q[j]>=0.9 else np.nan
    return d90-d10, d[i50]
def compose(k,r):
    rough=r/255
    if k=='A':
        a,b=load('rays',r),load('current',r); w=np.clip((0.5-rough)/0.35,0,1); return w*a+(1-w)*b
    return load(k,r)
KINDS=['pt','truth','current','rays','A','split','split-near']
res={}
for band in BANDS:
    print(f'== {band} band, mirror heights {BANDS[band]} m, window +-{WIN} px; 10-90 % width in px (50 % column offset)')
    print('rough  '+'  '.join(f'{k:>13}' for k in KINDS))
    for r in R:
        cells=[]
        for k in KINDS:
            img=compose(k,r)
            if img is None: cells.append(f'{"-":>13}'); continue
            d,p,rows=profile(img,BANDS[band]); wd,c50=width(d,p)
            res[(band,r,k)]=(wd,c50,d,p)
            cells.append(f'{wd:7.1f}({c50:+5.1f})')
        print(f'{r/255:.3f} '+'  '.join(cells), ' rows', rows)
np.save(f'{out}/profiles.npy', {f'{b}/{r}/{k}':(v[2],v[3]) for (b,r,k),v in res.items()}, allow_pickle=True)
