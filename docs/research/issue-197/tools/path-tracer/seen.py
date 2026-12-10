# seen.py: for floor points, the share of the first surfaces' light that comes from surfaces that the eye sees. 4096 cosine-spread rays
# leave each point. Each first surface counts with its light E / pi (direct and indirect, 256 samples), without its paint. The eye sees it
# when the ray from the eye toward it meets nothing more than 3% (at least 0.1 m) nearer. Rays from the eye start 0.8 m out, past the person's body.
# It also gives the share that comes along lines that the eye sees whole: 48 places on each line, evenly spread over the eye's angle, none of them
# behind a surface by more than 3% (at least 0.1 m). That is the most that a walk through one depth per direction can know, at any resolution.
from common import *
for sc in SC:
    d=Dump(sc); K,g,N,lo,hi,x0,x1=SC[sc]; yy,xx=np.mgrid[0:H,0:W]; ch=np.abs(d.p).max(-1)
    fl=(d.n[...,1]>.97)&(np.abs(xx-x0*W)<12)&(-d.p[...,1]>lo)&(-d.p[...,1]<hi)
    for b in (5,7,8,9,10,12,16):
        ii=np.argwhere(fl&(np.abs(ch-b)<.2))
        if not len(ii): continue
        y,x=ii[len(ii)//2]; n=d.n[y,x]; p=d.p[y,x]+.05*n; m=4096; i=np.arange(m); u=(i+.5)/m; a=2.3999632*i
        t=np.cross(n,[1,0,0]); t/=np.linalg.norm(t); w=np.sqrt(1-u)[:,None]*n+np.sqrt(u)[:,None]*(np.cos(a)[:,None]*t+np.sin(a)[:,None]*np.cross(n,t))
        env={'NOPLANET':'1'} if sc=='orbitcabin' else {}
        R=np.c_[np.broadcast_to(p,w.shape),w]; o=trace(sc,'hit',R,'seen',1,**env).reshape(-1,7); q=o[:,1:4]; hit=o[:,0]>0; E=trace(sc,'img',R,'seenE',256,**env).reshape(-1,2,3).sum(1)@LUM*hit
        r=np.linalg.norm(q,axis=1); e=q/np.maximum(r,1e-6)[:,None]
        v=trace(sc,'hit',np.c_[.8*e,e],'seen2',1,**env).reshape(-1,7); rv=np.where(v[:,0]>0,np.linalg.norm(v[:,1:4],axis=1),1e30); vis=hit&((rv>r-np.maximum(.1,.03*r))|(r<.9))
        A=p/np.linalg.norm(p); c=np.clip(e@A,-1,1); whole=np.arccos(c); f=(np.arange(48)+.5)/48; tu=whole[:,None]*f; sd=e-c[:,None]*A; sd/=np.maximum(np.linalg.norm(sd,axis=1),1e-9)[:,None]
        X=np.cos(tu)[...,None]*A+np.sin(tu)[...,None]*sd[:,None]; P0=np.linalg.norm(p); rl=1/np.maximum(np.sin(whole[:,None]-tu)/(np.sin(whole[:,None])+1e-12)/P0+np.sin(tu)/(np.sin(whole[:,None])+1e-12)/np.maximum(r,1e-6)[:,None],1e-12)
        z=trace(sc,'hit',np.c_[.8*X.reshape(-1,3),X.reshape(-1,3)],'seen3',1,**env).reshape(-1,7); zr=np.where(z[:,0]>0,np.linalg.norm(z[:,1:4],axis=1),1e30).reshape(rl.shape)
        whole_=vis&((zr>rl-np.maximum(.1,.03*rl))|(rl<.9)).all(1)
        top=np.argsort(-E)[:41]; print(f'{sc:10s} {b:3d} m: seen {100*vis.sum()/hit.sum():3.0f}% of the surfaces, {100*(E*vis).sum()/E.sum():3.0f}% of the light, {100*(E*whole_).sum()/E.sum():3.0f}% along lines seen whole; the brightest 1% of rays carry {100*E[top].sum()/E.sum():3.0f}%, of which seen {100*(E*vis)[top].sum()/E[top].sum():3.0f}%, at {np.median(q[top],0).round(1)}')
