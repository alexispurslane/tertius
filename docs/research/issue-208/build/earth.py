# earth.py: where the orbit cabin's light reaches the floor cells' up lobe, with the sun lighting only the planets (SUNFAR=1).
from bline import *
NR=200000; rng=np.random.default_rng(9); sc='orbitcabin'; v=Volc(f'{PT}/dumpc/i2.0/{sc}'); lo=v.G[2,:3]
for c in [2078,1754,1430,1105,781]:
    p=v.points(2)[c]+lo; q=rng.normal(size=(NR,3)); q/=np.linalg.norm(q,axis=1)[:,None]; q[:,1]=abs(q[:,1]); pts=np.concatenate([np.repeat(p[None],NR,0),q],1)
    r=trace(sc,'rad',pts,'ea',1,SUNFAR='1').reshape(-1,5); f=trace(sc,'prad',pts,'eb',4,SUNFAR='1').reshape(-1,5)
    x=f[:,2:]; hit=f[:,1]>0; out=~hit|~((x>=lo)&(x<lo+18)).all(1); far=hit&(np.linalg.norm(x,axis=1)>1000); cw=q[:,1]*2/NR
    s=lambda m,val: (val*m*cw).sum()
    print(f'cell {np.abs(p).max():.1f} m: up lobe all {s(1,f[:,0]):.4f} | first hit inside the box {s(~out,f[:,0]):.4f} | first hit outside: full path {s(out,f[:,0]):.4f}, of it the planet seen straight {s(far,f[:,0]):.4f}, first surface lit directly (what the far store can hold) {s(out,r[:,0]):.4f} | share of the up hemisphere that leaves the box {(out*cw).sum()/cw.sum():.3f}',flush=True)
