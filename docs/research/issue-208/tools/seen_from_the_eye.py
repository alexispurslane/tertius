# Of the far light (direct light of surfaces outside the box) that reaches each cell: the part whose surface the eye sees first
# (the far store today), and the part that the eye would see if the surfaces inside the box were left out (a second layer).
from vol import *
sc=sys.argv[1]; NR=3000000; env={'SUNFAR':'1'} if sc=='orbitcabin' else {}; v=Vol(sc); L=2; lo=v.grids[2,:3].astype(float); rng=np.random.default_rng(3)
cells=np.array(dict(orbitcabin=[2078,1430,781],w30=[2078,1754,1430,1106,782],cabin=[3698,4022,4346,4670,4994,5318])[sc]); P3=v.point(L,cells)
def exitT(d): # distance from the eye to the box's border along unit d
    with np.errstate(divide='ignore'): return np.where(d>0,(lo+18)/d,lo/d).min(1)
print(sc,'far light on the up lobe | the eye sees | the second layer sees | light by distance from the cell <10, 10-20, 20-50, >50 m | eff. elevation deg')
for c,p in zip(cells,P3):
    q=rng.normal(size=(NR,3)); q/=np.linalg.norm(q,axis=1)[:,None]; q[:,1]=abs(q[:,1]); o=trace(sc,'rad',np.concatenate([np.repeat(p[None],NR,0),q],1),'a7',1,**env).reshape(-1,5); x=o[:,2:]; out=(o[:,1]>0)&~((x>=lo)&(x<lo+18)).all(1)&(o[:,0]>0); x=x[out]; E=o[out,0]*q[out,1]*2/NR; el=np.degrees(np.arcsin(q[out,1])); dist=np.linalg.norm(x-p,axis=1)
    r=np.linalg.norm(x,axis=1); u=x/r[:,None]; h=trace(sc,'hit',np.concatenate([0*u,u],1),'a7h',1).reshape(-1,7); s1=(h[:,0]>0)&(np.linalg.norm(h[:,1:4],axis=1)>r*.995-.02)
    e=exitT(u); st=u*np.minimum(e,r-.03)[:,None]; h=trace(sc,'hit',np.concatenate([st,u],1),'a7h',1).reshape(-1,7); s2=(h[:,0]>0)&(np.linalg.norm(h[:,1:4],axis=1)>r*.995-.02); T_=E.sum()
    b=[E[(dist>=a)&(dist<z)].sum()/T_ for a,z in ((0,10),(10,20),(20,50),(50,1e9))]; print(f'{np.abs(p).max():.1f} m {T_:.4f} | {E[s1].sum()/T_:.3f} | {E[s2].sum()/T_:.3f} |',np.round(b,2),f'| {(E*el).sum()/T_:.1f}')
