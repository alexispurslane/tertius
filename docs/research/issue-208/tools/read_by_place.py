# The far light of the up lobe with the engine's own T_d per cell: today's border light, and the light read from the cell's place,
# from the eye's map (first) and from a store that leaves out the surfaces inside the box (layer). Traced far light for comparison.
from vol import *
sc=sys.argv[1]; NR=3000000; env={'SUNFAR':'1'} if sc=='orbitcabin' else {}; v=Vol(sc); L=2; lo=v.grids[2,:3].astype(float); rng=np.random.default_rng(3)
cells=np.array(dict(orbitcabin=[2078,1430,781],w30=[2078,1754,1430,1106,782],cabin=[3698,4022,4346,4670,4994,5318])[sc]); P3=v.point(L,cells)
def exitT(o,d):
    with np.errstate(divide='ignore'): return np.where(d>0,(lo+18-o)/d,(lo-o)/d).min(1)
def seen(x,st,u):
    h=trace(sc,'hit',np.concatenate([st,u],1),'a9h',1,**env).reshape(-1,7); r=np.linalg.norm(x,axis=1); return (h[:,0]>0)&(np.linalg.norm(h[:,1:4],axis=1)>r*.995-.02)
print(sc,'far light, one surface, up lobe: engine today | by place, the eye\'s map | by place, the layer | by place, all surfaces | traced')
for c,p in zip(cells,P3):
    f=v.fieldAt(L,np.array([c]))[0]; today=(f[:,3]*(v.border[:,2,:3]@LUM)).sum(); q=rng.normal(size=(NR,3)); q/=np.linalg.norm(q,axis=1)[:,None]; q[:,1]=abs(q[:,1]); T_=f[np.argmax(q@SRC.T,1),3]
    e=exitT(p,q); o=trace(sc,'rad',np.concatenate([p+q*e[:,None],q],1),'a9',1,**env).reshape(-1,5); E=o[:,0]*q[:,1]*2/NR; k=E>0; x=o[k,2:]; E=E[k]; T_=T_[k]; r=np.linalg.norm(x,axis=1); u=x/r[:,None]
    s1=seen(x,0*u,u); s2=seen(x,u*np.minimum(exitT(np.zeros(3),u),r-.03)[:,None],u)
    tr=trace(sc,'rad',np.concatenate([np.repeat(p[None],NR,0),q],1),'a9',1,**env).reshape(-1,5); xx=tr[:,2:]; out=(tr[:,1]>0)&~((xx>=lo)&(xx<lo+18)).all(1); t=(tr[:,0]*q[:,1])[out].sum()*2/NR
    print(f'{np.abs(p).max():.1f} m {today:.4f} | {(E*T_)[s1].sum():.4f} | {(E*T_)[s2].sum():.4f} | {(E*T_).sum():.4f} | {t:.4f}')
