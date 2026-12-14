# cmp308.py <scene> <spp>: the path trace's E/pi beside the engine's diffuse indirect light near a blocker's face.
import os,sys,subprocess,numpy as np
S=os.environ['M']; PT=f'{S}/pt/pt'; scene=sys.argv[1]; spp=int(sys.argv[2]); W,H=640,360; F='000'
LUM=np.array([.2126,.7152,.0722])
def srgb(v): return np.where(v<=.04045,v/12.92,((v+.055)/1.055)**2.4)
def load(tag,cfg):
    D=f'{S}/pt308/{tag}/{scene}-{cfg}'; rd=lambda n,c:np.fromfile(f'{D}/{n}-{F}.bin',np.float32).reshape(H,W,c)
    o=dict(D=D,hdr=rd('hdr',4)[...,:3],dd=rd('dd',4)[...,:3],ds=rd('ds',4)[...,:3],em=rd('em',4)[...,:3],base=srgb(rd('base',4)/255)[...,:3],dist=rd('dist',1)[...,0])
    cam=np.fromfile(f'{D}/camera-{F}.bin',np.float32).reshape(-1,4); X,Y=np.meshgrid(np.arange(W)+.5,np.arange(H)+.5)
    Mi=np.linalg.inv(cam[5:9].astype(float)); q=np.stack([X/W*2-1,Y/H*2-1,np.full_like(X,.5),np.ones_like(X)],-1)@Mi; d=q[...,:3]/q[...,3:]; d/=np.linalg.norm(d,axis=-1,keepdims=True)
    o['ray']=np.where(((d@cam[2,:3])<0)[...,None],-d,d); o['p']=o['ray']*o['dist'][...,None]; return o
ref=load('main','on')
p=ref['p']; floor=(np.abs(p[...,1]+1.5)<0.01)&(ref['dist']>0)
if scene=='lampbox':
    gap=-1.25-p[...,2]; sel=floor&(np.abs(p[...,0])<0.2)&(gap<0)&(gap>-0.30); gap=-gap   # in front of the face, along +z
else:
    gap=1.5-p[...,0]; sel=floor&(gap>0)&(gap<0.30)&(p[...,2]<-2)&(p[...,2]>-6)
ys,xs=np.nonzero(sel); print(scene,len(ys),'pixels')
cache=f'{S}/pt308/{scene}-{spp}.npy'
if not os.path.exists(cache):
    t=ref['dist'][ys,xs]; r=ref['ray'][ys,xs]; P=np.concatenate([r*np.maximum(t-.05,0)[:,None],r],-1).astype(np.float64)
    a,b=f'{S}/pt308/in-{scene}.bin',f'{S}/pt308/out-{scene}.bin'; P.tofile(a)
    subprocess.run([PT,ref['D'],F,'img',a,b,str(spp)],check=True); np.save(cache,np.fromfile(b).reshape(-1,6)); os.remove(a); os.remove(b)
o=np.load(cache); pt=o[:,:3]
def ind(tag,cfg):
    e=load(tag,cfg); v=(e['hdr']-e['dd']-e['ds']-e['em'])[ys,xs]/np.maximum(e['base'][ys,xs],1e-3); return v
runs={'main off':ind('main','off'),'main on':ind('main','on'),'fix on':ind('fix','on')}
g=gap[ys,xs]; edges=[0,.01,.02,.04,.06,.10,.15,.20,.30]
print('gap (m)      pixels  path trace E/pi (rgb)        '+'  '.join(f'{k:>22}' for k in runs))
for lo,hi in zip(edges,edges[1:]):
    m=(g>=lo)&(g<hi)
    if not m.any(): continue
    ref_=pt[m].mean(0)
    row=f'{lo:.2f}-{hi:.2f}  {m.sum():6d}  {ref_[0]:.4f} {ref_[1]:.4f} {ref_[2]:.4f}  '
    for k,v in runs.items():
        r=v[m].mean(0)/np.maximum(ref_,1e-9); row+=f'  {r[0]:.3f} {r[1]:.3f} {r[2]:.3f} (x pt)'
    print(row)
# Over the foot (gap under 0.10 m), the mean of |engine/pt - 1| in luminance.
m=g<0.10
for k,v in runs.items():
    print(k,'foot luminance / pt:',round(float((v[m]@LUM).mean()/(pt[m]@LUM).mean()),3))
