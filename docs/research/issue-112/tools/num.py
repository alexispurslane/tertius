# num.py <work folder> <197's takes>: the floor's step with the diffuse and the specular part apart, and the engine's rough reflection over the traced one.
#   step     the display level (Rec. 709 luma, 0 to 255) of the floor at 7.5 to 8 m minus the level at 6 to 6.5 m (band.py's rule), from the stills.
#   diffuse, specular   the composite's indirect light at 7.5 to 8 m over the light at 6 to 6.5 m. 1 is no step.
import sys,os,numpy as np
from PIL import Image
S,K=sys.argv[1:3]; sys.path.insert(0,S+'/pt')
from readout import decode
L=np.array([.2126,.7152,.0722]); V=('volume','map','map-scaled','map-darkened')
B={'cabin':0,'walk30':4,'deck':-3.25}
def ro(sc,v,m): return decode(f'{S}/ro-out/{sc}-{v}-{m}.png')
def lin(x,b): return 2**((x-.5)*16-b)
for sc,up,nf in (('deck',(1,0),f'{K}/g/deck-o-r6.png'),('cabin',(0,1),f'{K}/g/cabin-o-r6.png'),('walk30',(0,1),f'{K}/w30/w30-o-r6.png')):
    vs=[v for v in V if os.path.exists(f'{S}/ro-out/{sc}-{v}-1.png')]
    m2=ro(sc,'volume',2); h,w=m2.shape[:2]; ch=m2[...,2]*32; rough=m2[...,0]; b=B[sc]
    n=decode(nf); n=n if n.shape[:2]==(h,w) else np.dstack([np.asarray(Image.fromarray(n[...,i].astype('float32')).resize((w,h),Image.NEAREST)) for i in range(3)]); n=n[...,:2]*2-1
    yy,xx=np.mgrid[0:h,0:w]; fl=(np.abs(n-np.array(up,float)).max(2)<.15)&(yy>h*.45)
    I={v:np.asarray(Image.open(f'{S}/st/{sc}-{v}.png').convert('RGB').resize((w,h),Image.BOX),float)@L for v in vs}
    R={v:ro(sc,v,1) for v in vs}
    print(f'== {sc} {w}x{h}, floor roughness median {np.median(rough[fl]):.2f}')
    for lo,hi in ((0,.2),(.2,.4),(.4,.6),(.6,.8),(.8,1)):
        m=fl&(xx>=lo*w)&(xx<hi*w); near,far,five,eight=[m&(np.abs(ch-c)<.25) for c in (6.25,7.75,4.75,8.25)]
        if min(near.sum(),far.sum())<60: continue
        o=[]
        for v in vs:
            q=lambda c,k:np.median(lin(R[v][...,c][k],b))
            o.append(f'{v} step {np.median(I[v][far])-np.median(I[v][near]):+6.1f} diff {q(0,far)/q(0,near):.2f} spec {q(1,far)/q(1,near):5.2f}'+(f' (5 to 8 m: {q(0,eight)/q(0,five):.2f} {q(1,eight)/q(1,five):.2f})' if min(five.sum(),eight.sum())>=60 else ''))
        print(f' {lo:.1f}-{hi:.1f} '+' | '.join(o))
    t={'cabin':'cabin','walk30':'w30'}.get(sc)
    if not t: continue
    T=np.load(f'{S}/pt/spec-{t}.npy')[...,:3]@L; f=h//180; box=lambda a:a[:180*f,:320*f].reshape(180,f,320,f).mean((1,3))
    W4=box(lin(ro(sc,'volume',4)[...,0],0)); r2=box(rough); c2=box(ch); ok=(r2>.5)&(T>0)&(W4>1e-3); fl2=box(fl*1.)>.9
    for name,msk in (('floor',fl2),('all rough',np.ones_like(fl2))):
        for a,z in ((0,3),(3,5),(5,8),(8,16)):
            k=ok&msk&(c2>=a)&(c2<z)
            if k.sum()<40: continue
            tr=T*W4
            print(f'  {name:9s} {a:2d}-{z:2d} m n {k.sum():5d} traced {tr[k].mean():.4f} | engine/traced, mean light:',' '.join(f'{v} {box(lin(R[v][...,1],b))[k].mean()/tr[k].mean():6.2f}' for v in vs),'| mean |log2| in tiles:',end=' ')
            # 8 x 8 blocks of the 180 x 320 grid keep the tracer's noise small
            yb,xb=np.nonzero(k); ib=(yb//8)*1000+xb//8
            for v in vs:
                e=box(lin(R[v][...,1],b)); u,inv=np.unique(ib,return_inverse=True); se=np.bincount(inv,e[k]); st=np.bincount(inv,tr[k]); c=np.bincount(inv)
                g=c>=16; print(f'{v} {np.abs(np.log2(np.maximum(se[g],1e-9)/np.maximum(st[g],1e-9))).mean():.2f}',end=' ')
            print()
