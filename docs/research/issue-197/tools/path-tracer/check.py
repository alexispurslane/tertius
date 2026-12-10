# The tracer against the engine: the distance to the surface and the direct diffuse light over a grid of pixels.
from common import *
rng=np.random.default_rng(1)
for sc in SC:
    d=Dump(sc); ys,xs=np.mgrid[12:H:36,12:W:40]; ys,xs=ys.ravel(),xs.ravel(); ok=(d.dist[ys,xs]>0)&(d.dist[ys,xs]<60); ys,xs=ys[ok],xs[ok]
    r=d.ray[ys,xs]; o=trace(sc,'irr',np.c_[np.zeros_like(r),r],'check',2560).reshape(-1,16); t=np.linalg.norm(o[:,6:9],axis=1); e=abs(t-d.dist[ys,xs])/d.dist[ys,xs]
    print(sc,'points',len(ys),'distance error pct 50/90/95',np.percentile(e,[50,90,95]).round(5))
    b=d.base[ys,xs]@LUM; eng=(d.dd[ys,xs]@LUM)/np.maximum(b,1e-4); g=(e<.01)&(b>.02)&((o[:,9:12]*d.n[ys,xs]).sum(1)>.98); tr=o[:,12]; lit=g&(np.maximum(tr,eng)>1e-3*np.median(eng[g]+1e-9)); q=eng[lit]/np.maximum(tr[lit],1e-9)
    print('  direct E/pi engine over tracer, pct 10/25/50/75/90',np.percentile(q,[10,25,50,75,90]).round(3),'n',lit.sum(),'sums',eng[lit].sum().round(3),tr[lit].sum().round(3),'median light',np.median(tr[lit]).round(4))
