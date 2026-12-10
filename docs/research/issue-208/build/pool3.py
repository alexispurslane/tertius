# pool3.py: the ceiling of turned lines. Each of the 32 cones is cut into k x k parts. Each part has one exact line from the cell to the box's face: open or closed. Where it is open, the part
# brings the mean light of the part's directions, read from the line's place on the face outward, as design C reads it. The up lobe is the sum over the parts, so it is the mean over the turns
# when each turn sweeps one part of each cone. The sweeps' own spread on the grid is not in it.
from bline import *
np.set_printoptions(suppress=True,linewidth=200,precision=3); NR=3000000; rng=np.random.default_rng(6); M2=64
ROW=dict(w30=[2078,1754,1430,1106,782],cabin=[3698,4022,4346,4670,4994,5318],orbitcabin=[2078,1754,1430,1105,781])
def frame(a): t=np.cross(a,[0,1,0]); t/=np.linalg.norm(t); return t,np.cross(a,t)
FR=[frame(a) for a in SRC]; T1=np.array([f[0] for f in FR]); T2=np.array([f[1] for f in FR])
q=rng.normal(size=(NR,3)); q/=np.linalg.norm(q,axis=1)[:,None]; d=np.argmax(q@SRC.T,1); a,b=(q*T1[d]).sum(1),(q*T2[d]).sum(1)
for sc,row in ROW.items():
    e_=SUN.get(sc,{}); v=Volc(f'{PT}/dumpc/i2.0/{sc}'); lo=v.G[2,:3]; print(f'{sc}: traced, then k x k parts per cone for k = 1, 2, 3, 4: up lobe (and its share of the traced light)')
    for c in row:
        p=v.points(2)[c]+lo; h=q[:,1]>0; tr=trace(sc,'rad',np.concatenate([np.repeat(p[None],h.sum(),0),q[h]],1),'pool',1,**e_).reshape(-1,5); x=tr[:,2:]; out=(tr[:,1]==0)|~((x>=lo)&(x<lo+18)).all(1); true=(tr[:,0]*out*q[h,1]).sum()*4/NR; r=[]
        for k in (1,2,3,4):
            g=d*k*k+np.clip(((a/.36+1)/2*k).astype(int),0,k-1)*k+np.clip(((b/.36+1)/2*k).astype(int),0,k-1); m=32*k*k; n=np.bincount(g,minlength=m); ok=np.nonzero(n>M2)[0]
            mid=np.stack([np.bincount(g,q[:,j],m) for j in range(3)],1); mid/=np.maximum(np.linalg.norm(mid,axis=1),1e-9)[:,None]; w=np.bincount(g,np.maximum(q[:,1],0),m)*4/NR; s=np.argsort(g,kind='stable'); st=np.concatenate([[0],np.cumsum(n)])[:-1]
            ok=ok[w[ok]>0]; dirs=mid[ok]; t=trace(sc,'rad',np.concatenate([np.repeat(p[None],len(ok),0),dirs],1),'pool',1,**e_).reshape(-1,5); y=t[:,2:]; o=(t[:,1]==0)|~((y>=lo)&(y<lo+18)).all(1); ok,dirs=ok[o],dirs[o]
            if not len(ok): r.append(0.); continue
            f=p+dirs*exitT(p,dirs,lo,18)[:,None]; R=np.stack([q[s[st[i]:st[i]+M2]] for i in ok]); L=trace(sc,'rad',np.concatenate([np.repeat(f,M2,0),R.reshape(-1,3)],1),'pool',4,**e_).reshape(-1,M2,5)[...,0].mean(1); r.append((L*w[ok]).sum())
        print(f'  {np.abs(p).max():.1f} m | {true:.4f} |',' '.join(f'{z:.4f} ({z/true:.2f})' for z in r),flush=True)
