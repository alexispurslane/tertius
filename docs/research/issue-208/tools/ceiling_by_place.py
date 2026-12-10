# The ceiling over the floor row: the far light of the down lobe. Engine today, by place (the eye's map, the layer) with the engine's T_d, traced.
from vol import *
sc=sys.argv[1]; NR=1500000; env={'SUNFAR':'1'} if sc=='orbitcabin' else {}; v=Vol(sc); L=2; n=18; lo=v.grids[2,:3].astype(float); rng=np.random.default_rng(3)
cells=np.array(dict(orbitcabin=[2078,1430,781],w30=[2078,1430,782],cabin=[3698,4346,4994])[sc]); P3=v.point(L,cells)
h=trace(sc,'hit',np.concatenate([P3,np.repeat([[0,1.,0]],len(P3),0)],1),'c1',1,**env).reshape(-1,7); q=h[:,1:4]-[0,.3,0]; print('ceiling heights over the eye',h[:,2].round(2)); cc=np.floor(q-lo).astype(int); cells=cc[:,0]+n*(cc[:,1]+n*cc[:,2]); P3=v.point(L,cells)
def exitT(o,d):
    with np.errstate(divide='ignore'): return np.where(d>0,(lo+18-o)/d,(lo-o)/d).min(1)
def seen(x,st,u):
    h=trace(sc,'hit',np.concatenate([st,u],1),'c1h',1,**env).reshape(-1,7); r=np.linalg.norm(x,axis=1); return (h[:,0]>0)&(np.linalg.norm(h[:,1:4],axis=1)>r*.995-.02)
for c,p in zip(cells,P3):
    f=v.fieldAt(L,np.array([c]))[0]; today=(f[:,3]*(v.border[:,3,:3]@LUM)).sum(); q=rng.normal(size=(NR,3)); q/=np.linalg.norm(q,axis=1)[:,None]; q[:,1]=-abs(q[:,1]); T_=f[np.argmax(q@SRC.T,1),3]
    o=trace(sc,'rad',np.concatenate([p+q*exitT(p,q)[:,None],q],1),'c1',1,**env).reshape(-1,5); E=-o[:,0]*q[:,1]*2/NR; k=E>0; x=o[k,2:]; E=E[k]; T_=T_[k]; r=np.linalg.norm(x,axis=1); u=x/r[:,None]; s1=seen(x,0*u,u); s2=seen(x,u*np.minimum(exitT(np.zeros(3),u),r-.03)[:,None],u)
    tr=trace(sc,'rad',np.concatenate([np.repeat(p[None],NR,0),q],1),'c1',1,**env).reshape(-1,5); xx=tr[:,2:]; out=(tr[:,1]>0)&~((xx>=lo)&(xx<lo+18)).all(1); t=-(tr[:,0]*q[:,1])[out].sum()*2/NR; ti=-(tr[:,0]*q[:,1])[~out].sum()*2/NR
    print(f'{sc} at {p.round(2)} far, down lobe: today {today:.5f} | place, eye map {(E*T_)[s1].sum():.5f} | place, layer {(E*T_)[s2].sum():.5f} | traced {t:.5f} || whole down lobe today {v.filtered[FIRST[L]+c,3,:3]@LUM:.5f}, traced from inside {ti:.5f}')
