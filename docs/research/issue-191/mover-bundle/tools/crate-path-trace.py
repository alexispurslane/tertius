# A path trace of CrateStopProbe's room at floor points beside the crate, and the levels of the films there.
import numpy as np, sys
from PIL import Image
rng=np.random.default_rng(1)
def boxes(at,s,crate):
    b=[((-3,-1.7,-9),(3,-1.5,2),.5,0),((-3,1.3,-9),(3,1.5,2),.5,0),((-3.2,-1.7,-9),(-3,1.5,2),.5,0),((3,-1.7,-9),(3.2,1.5,2),.5,0),
       ((-3.2,-1.7,-9.2),(3.2,1.5,-9),.5,0),((-3.2,-1.7,2),(3.2,1.5,2.2),.5,0),((-2.6,1.2,-8),(-1.8,1.28,1),0,6),((1.8,1.2,-8),(2.6,1.28,1),0,6)]
    if crate: b.append((tuple(at-s/2),tuple(at+s/2),1/3,0))
    return [np.array([x[i] for x in b],float) for i in range(4)]
def cosdir(n):
    u,v=rng.random((2,len(n))); r=np.sqrt(u); d=np.stack([r*np.cos(6.28318*v),r*np.sin(6.28318*v),np.sqrt(1-u)],1)
    a=np.argmax(np.abs(n),1); out=np.zeros_like(d); i=np.arange(len(n)); s=np.sign(n[i,a])
    out[i,a]=d[:,2]*s; out[i,(a+1)%3]=d[:,0]; out[i,(a+2)%3]=d[:,1]; return out
def E(p,sc,N=60000):
    lo,hi,al,em=sc; o=np.repeat(p[None],N,0)+[0,1e-5,0]; n=np.repeat([[0,1.,0]],N,0); T=np.ones(N); L=np.zeros(N)
    for b in range(6):
        d=cosdir(n); d=np.where(abs(d)<1e-9,1e-9,d)
        t0=(lo[None]-o[:,None])/d[:,None]; t1=(hi[None]-o[:,None])/d[:,None]; a=np.minimum(t0,t1); z=np.maximum(t0,t1)
        near=a.max(2); far=z.min(2); t=np.where((near<far)&(near>1e-6),near,1e9); k=t.argmin(1); i=np.arange(len(o)); tt=t[i,k]
        ok=tt<1e8; ax=a[i,k].argmax(1); L+=np.where(ok,T*em[k],0); T=np.where(ok,T*al[k],0)
        o=o+d*tt[:,None]*ok[:,None]; n=np.zeros_like(o); n[i,ax]=-np.sign(d[i,ax]); o=o+n*1e-5
    return L.mean()
dist,s=float(sys.argv[2]),float(sys.argv[3]); place=sys.argv[4]; at=np.array([float(sys.argv[5]),-1.5+s/2,float(sys.argv[6])])
pitch=np.arctan2(1.3,dist); fov=float(sys.argv[7])
def px(p):
    c,sn=np.cos(pitch),np.sin(pitch); y=p[1]*c-p[2]*sn*1; 
    # camera pitched down: rotate the world up by pitch
    yy=p[1]*c-p[2]*sn; zz=p[1]*sn+p[2]*c
    f=270/np.tan(fov/2); return 480+p[0]/-zz*f, 270-yy/-zz*f
ims={f'{t}{f}':np.asarray(Image.open(f'{sys.argv[1]}/{t}/crate-{dist:g}-{s:g}-{place}-{f:03d}.png').convert('RGB')).astype(float).mean(2) for t in('new',) for f in(39,40)}
full=boxes(at,s,True); bare=boxes(at,s,False)
print('side, cm off: radiance with crate, without, ratio | level moving, at rest')
for name,dirv in (('left',(-1,0,0)),('right',(1,0,0)),('front',(0,0,1))):
    for cm in (3,8,15,25,40,60):
        p=at+np.array(dirv)*(s/2+cm/100); p[1]=-1.5; x,y=px(p); xi,yi=int(x),int(y)
        if not(2<xi<957 and 2<yi<537): continue
        a,b=E(p,full),E(p,bare); m=[ims[k][yi-2:yi+3,xi-2:xi+3].mean() for k in ims]
        print(f'{name:5} {cm:2} cm px {xi},{yi}: {a*.5:.3f} {b*.5:.3f} {a/b:.2f} | {m[0]:.0f} {m[1]:.0f}')
