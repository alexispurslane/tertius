# pool2.py: the ceilings of a better blocking for the far light of the rows' cells (the up lobe, light straight from outside). T is the engine's share of direction d that reaches the box's
# face. "open": the true share of the cone's rays that leave the box. Each direction's light is what the sweep brings with the exact border (X/T), or where T is 0 the cone's mean light from the cell.
# "k parts": each cone split into k parts, each with its own true open share and its own mean light, so that a bright part behind an opening counts as bright.
from bline import *
np.set_printoptions(suppress=True,linewidth=200,precision=3); NR=3000000; rng=np.random.default_rng(4); ROW=dict(w30=[2078,1754,1430,1106,782],cabin=[3698,4022,4346,4670,4994,5318])
def frame(a): t=np.cross(a,[0,1,0]); t/=np.linalg.norm(t); return t,np.cross(a,t)
FR=[frame(a) for a in SRC]; T1=np.array([f[0] for f in FR]); T2=np.array([f[1] for f in FR])
for sc,row in ROW.items():
    v=Volc(f'{PT}/dumpc/i2.0/{sc}'); D,Q,I=cones(v); X=exact(sc,D,Q)[...,0].mean(1); lo=v.G[2,:3]; A=np.stack([toB(D,I,X),toB(D,I,np.ones(len(D)))],-1); F=v.sweep(lambda d,o:A[d][(o[:,0]+1)+20*((o[:,1]+1)+20*(o[:,2]+1))])[2]; st=store(f'{PT}/dumpc/i2.0/{sc}'); K=eyeShape(st[0],st[2])[0][:,2]
    print(f'{sc}: dist | traced | C: plain, shape | open share: plain, shape | 4 parts | 16 parts | first fix, of it along directions without true light')
    for c in row:
        p=v.points(2)[c]+lo; q=rng.normal(size=(NR,3)); q/=np.linalg.norm(q,axis=1)[:,None]; q[:,1]=abs(q[:,1]); d=np.argmax(q@SRC.T,1); e=exitT(p,q,lo,18); o=trace(sc,'rad',np.concatenate([p+q*e[:,None],q],1),'pool',1).reshape(-1,5)[:,0]
        tr=trace(sc,'rad',np.concatenate([np.repeat(p[None],NR,0),q],1),'pool',1).reshape(-1,5); x=tr[:,2:]; out=(tr[:,1]==0)|~((x>=lo)&(x<lo+18)).all(1); cs=q[:,1]*2/NR; true=np.bincount(d,tr[:,0]*out*cs,32); layer=np.bincount(d,o*cs,32)
        n=np.maximum(np.bincount(d,minlength=32),1); op=np.bincount(d,out*1.,32)/n; mean=np.bincount(d,o,32)/n; T=F[:,c,1]; L=np.where(T>.01,F[:,c,0]/np.maximum(T,1e-9),mean)
        def parts(k):
            a,b=(q*T1[d]).sum(1),(q*T2[d]).sum(1); u=np.zeros(NR,int)
            g=np.clip(((a/.36+1)/2*k).astype(int),0,k-1)*k+np.clip(((b/.36+1)/2*k).astype(int),0,k-1); i=d*k*k+g; m=32*k*k; N=np.maximum(np.bincount(i,minlength=m),1); return (np.bincount(i,o,m)/N*np.bincount(i,out*1.,m)/N*np.bincount(i,cs,m)).sum()
        ff=layer*T; print(f'  {np.abs(p).max():.1f} m | {true.sum():.3f} | {(F[:,c,0]*CW[:,2]).sum():.3f} {(F[:,c,0]*K).sum():.3f} | {(L*op*CW[:,2]).sum():.3f} {(L*op*K).sum():.3f} | {parts(2):.3f} | {parts(4):.3f} | {ff.sum():.3f} {ff[true<.1*ff].sum():.3f}',flush=True)
