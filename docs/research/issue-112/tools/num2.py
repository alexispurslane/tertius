# num2.py <work folder>: num.py's floor step for the scenes whose normals come from readout mode 5
import sys,os,numpy as np; from PIL import Image
S=sys.argv[1]; sys.path.insert(0,S+'/pt'); from readout import decode
L=np.array([.2126,.7152,.0722]); B={'orbitcabin':4,'handoff540':-6.25,'hallway':4.25,'crowd':-9.25}; V=('volume','map','map-darkened')
for sc,b in B.items():
    if not all(os.path.exists(f'{S}/ro-out/{sc}-{x}.png') for x in ('volume-2','volume-5','map-1','map-darkened-1')): print(sc,'missing'); continue
    r=lambda v,m: decode(f'{S}/ro-out/{sc}-{v}-{m}.png'); m2=r('volume',2); h,w=m2.shape[:2]; ch=m2[...,2]*32; n=(r('volume',5)[...,:3]-.5)/.48
    yy,xx=np.mgrid[0:h,0:w]; low=(yy>h*.75)&(np.abs(np.linalg.norm(n,axis=2)-1)<.1); q=np.round(n[low],1); u,c=np.unique(q,axis=0,return_counts=True); up=u[c.argmax()]
    fl=(np.abs(n-up).max(2)<.15)&(yy>h*.45); hit=np.abs(np.linalg.norm(n,axis=2)-1)<.1
    rr=m2[...,0][hit]; print(f'== {sc} {w}x{h} floor normal {up} ({c.max()/low.sum():.0%} of the low quarter), floor roughness {np.median(m2[...,0][fl]):.2f}; surface pixels with roughness over 0.5: {100*(rr>.5).mean():.1f}%, 0.4 to 0.5: {100*((rr>.4)&(rr<=.5)).mean():.1f}%, 0.3 to 0.4: {100*((rr>.3)&(rr<=.4)).mean():.1f}%; floor distances {np.percentile(ch[fl],[1,99]).round(1)}')
    I={v:np.asarray(Image.open(f'{S}/st/{sc}-{v}.png').convert('RGB').resize((w,h),Image.BOX),float)@L for v in V}; R={v:2**((r(v,1)-.5)*16-b) for v in V}
    for lo in (0,.2,.4,.6,.8):
        m=fl&(xx>=lo*w)&(xx<(lo+.2)*w); near,far=[m&(np.abs(ch-c)<.25) for c in (6.25,7.75)]
        if min(near.sum(),far.sum())<60: continue
        print(f' {lo:.1f} '+' | '.join(f'{v} step {np.median(I[v][far])-np.median(I[v][near]):+.1f} diff {np.median(R[v][...,0][far])/np.median(R[v][...,0][near]):.2f} spec {np.median(R[v][...,1][far])/np.median(R[v][...,1][near]):.2f}' for v in V))
