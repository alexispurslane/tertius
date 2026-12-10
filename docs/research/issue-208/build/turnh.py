# turnh.py: the underside of the walk's lamp housing at the upper left (left_bottom in housing.py). Its cell's light along the
# housing's normal, from the light straight from outside: traced, and for each design and part count.
from turnlib import *
d0=Dump('w30'); a,b,c,e=(.12,.085,.15,.12); ys,xs=np.mgrid[int(b*720):int(e*720),int(a*1280):int(c*1280)]; ys,xs=ys.ravel(),xs.ravel(); k_=d0.dist[ys,xs]>0; ys,xs=ys[k_],xs[k_]
p=np.median(d0.p[ys,xs],0); nrm=np.median(d0.n[ys,xs],0); nrm/=np.linalg.norm(nrm); cell=np.floor(p-lo).astype(int); ci=cell[0]+18*(cell[1]+18*cell[2])
fp=v.points(2)[ci]+lo; print('housing point',p.round(2),'normal',nrm.round(2),'cell',cell,'field point',fp.round(2),flush=True)
NR=1000000; rng=np.random.default_rng(4); q=rng.normal(size=(NR,3)); q/=np.linalg.norm(q,axis=1)[:,None]; q*=np.sign(q@nrm)[:,None]
def tr(at):
    t=trace(sc,'rad',np.concatenate([np.repeat(at[None],NR,0),q],1),'hous2',1).reshape(-1,5); x=t[:,2:]; out=(t[:,1]==0)|~((x>=lo)&(x<lo+18)).all(1); return (t[:,0]*out*(q@nrm)).sum()*2/NR
print('traced, light straight from outside along the normal: at the field point %.4f, at the housing 5 cm off its surface %.4f'%(tr(fp),tr(p+.05*nrm)),flush=True)
for k in (1,2,3):
    PA,P=parts(k); B=borders(PA,P); NP=[len(P[d]) for d in range(32)]
    wn=np.zeros((32,max(NP)))   # E / pi weights: the cosine to the normal times each direction's solid angle, over pi
    for d in range(32):
        for pp in range(NP[d]): s_=PA[d]==pp; wn[d,pp]=np.maximum(CONE[d][s_]@nrm,0).sum()*W_[d]/64/np.pi
    val=0
    for j in range(max(NP)):
        pick=lambda L,d,C,j=j: np.full(len(C),j%NP[d]); bord=lambda d,o,j=j: B[d,j%NP[d]][ID(o)]
        F=sweepW(bord,Wturn(P,pick))[2]
        val+=sum(wn[d,j%NP[d]]*F[d][ci] for d in range(32) if j<NP[d])
    print(f'k={k}: time design, settled, along the normal: {val:.4f}',flush=True)
