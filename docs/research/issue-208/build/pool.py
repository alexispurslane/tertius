# pool.py: why design C loses the window light on the exit cabin's near floor although its border is exact. The up lobe of the cells at 2.4 and 3.4 m, direction by direction.
# The sweep is linear, so a sweep of coordinates in place of light gives where on the box's faces a cell's light of direction d comes from (mean place and spread).
from bline import *
np.set_printoptions(suppress=True,linewidth=200,precision=3); sc='cabin'; NR=4000000; rng=np.random.default_rng(3); v=Volc(f'{PT}/dumpc/i2.0/{sc}'); D,Q,I=cones(v); X=exact(sc,D,Q)[...,0].mean(1); lo=v.G[2,:3]
B=toB(D,I,X); one=toB(D,I,np.ones(len(D))); co=[toB(D,I,Q[:,k]) for k in range(3)]; sq=toB(D,I,(Q**2).sum(1)); A=np.stack([B,one,*co,sq],-1)
F=v.sweep(lambda d,o:A[d][(o[:,0]+1)+20*((o[:,1]+1)+20*(o[:,2]+1))])[2]; cells=np.array([3698,4022]); P=v.points(2)[cells]+lo
old=Vol(sc); K,_,_=eyeShape(*store(f'{PT}/dumpc/i2.0/{sc}')[::2]) if False else eyeShape(*[store(f'{PT}/dumpc/i2.0/{sc}')[k] for k in (0,2)])
for c,p in zip(cells,P):
    q=rng.normal(size=(NR,3)); q/=np.linalg.norm(q,axis=1)[:,None]; q[:,1]=abs(q[:,1]); d=np.argmax(q@SRC.T,1); n=np.bincount(d,minlength=32); e=exitT(p,q,lo,18)
    o=trace(sc,'rad',np.concatenate([p+q*e[:,None],q],1),'pool',1).reshape(-1,5)[:,0]; tr=trace(sc,'rad',np.concatenate([np.repeat(p[None],NR,0),q],1),'pool',1).reshape(-1,5); x=tr[:,2:]; out=(tr[:,1]==0)|~((x>=lo)&(x<lo+18)).all(1)
    s=lambda w:np.bincount(d,w*q[:,1]*2/NR,32); near=s(tr[:,0]*out); layer=s(o); open_=np.bincount(d,out*1.,32)/np.maximum(n,1); mean=np.bincount(d,o,32)/np.maximum(n,1); bright=np.bincount(d,out*o,32)/np.maximum(np.bincount(d,out*1.,32),1)
    f=F[:,c]; T=f[:,1]; Tg=old.fieldAt(2,np.array([c]))[0][:,3]; m=f[:,2:5]/np.maximum(T,1e-9)[:,None]; sp=np.sqrt(np.maximum(f[:,5]/np.maximum(T,1e-9)-(m**2).sum(1),0)); line=p+SRC*exitT(np.repeat(p[None],32,0),SRC,lo,18)[:,None]
    plain=f[:,0]*CW[:,2]; shape=f[:,0]*K[:,2]
    print(f'\ncell at {np.abs(p).max():.1f} m, place {p.round(2)}: up lobe traced {near.sum():.3f} | first fix {(layer*T).sum():.3f} | C plain {plain.sum():.3f} | C shape {shape.sum():.3f}')
    print(' d  source              | traced  first   C plain C shape | open share, T (CPU, GPU) | cone light: whole cone seen from the cell, its open part, what the sweep brings (X/T) | straight exit; sweep exit mean, spread m')
    for k in np.argsort(-(near+layer*T))[:10]: print(f'{k:2} {SRC[k].round(2)!s:20}| {near[k]:.3f}  {layer[k]*T[k]:.3f}  {plain[k]:.3f}  {shape[k]:.3f} | {open_[k]:.2f}  {T[k]:.3f} {Tg[k]:.3f} | {mean[k]:7.2f} {bright[k]:7.2f} {f[k,0]/max(T[k],1e-9):7.2f} | {line[k].round(1)}; {m[k].round(1)} {sp[k]:.1f}')
    g=T>0; print('   if the sweep brought each direction the cone light seen from the cell: plain',(mean*T*CW[:,2]).sum().round(3),'| its open part:',(bright*T*CW[:,2]).sum().round(3),'| true open share x true open light, plain cosines',(bright*open_*CW[:,2]).sum().round(3))
