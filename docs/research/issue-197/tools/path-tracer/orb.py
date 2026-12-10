# Which engine pixels of the orbit cabin see Earth or outdoors, and what the tracer says there.
from common import *
sc='orbitcabin'; d=Dump(sc); L=d.hdr@LUM; dd=d.dd@LUM
far=d.dist>1000; sky=d.dist<=0
print('far px',far.sum(),'sky px',sky.sum(),'ray.y of far',d.ray[far][:,1].min() if far.any() else None, d.ray[far][:,1].max() if far.any() else None)
if far.any(): print('far hdr pct',np.percentile(L[far],[5,50,95]),'dd',np.percentile(dd[far],[5,50,95]),'base',np.median(d.base[far],0),'dist',np.percentile(d.dist[far],[5,50,95]))
# ceiling points: cast a fan of primary rays down through the side windows
from numpy import sin,cos
ii=np.argwhere((d.n[...,1]<-.98)&(abs(d.dist*d.ray[...,2])>6)); y,x=ii[len(ii)//2]; p=d.p[y,x]-np.array([0,.02,0]); print('ceiling point',p)
th=np.radians(np.arange(1,90,2)); ph=np.radians(np.arange(0,360,3)); T,P=np.meshgrid(th,ph,indexing='ij'); r=np.stack([sin(T)*cos(P),-cos(T),sin(T)*sin(P)],-1).reshape(-1,3)
o=trace(sc,'irr',np.c_[np.broadcast_to(p,r.shape),r],'orb',256).reshape(-1,16); dist=np.linalg.norm(o[:,6:9]-p,axis=1); e=dist>1e4
w=(sin(T)*cos(T)).ravel(); print('cos-weighted share that meets a planet',(w*e).sum()/w.sum(),'direct E/pi on planet',np.percentile(o[e,12],[5,50,95]) if e.any() else 0)
if e.any():
    print('elevations below horizontal (deg)',np.percentile(90-np.degrees(T.ravel()[e]),[0,50,100]),'azimuth',np.unique((np.degrees(P.ravel()[e])/15).astype(int)*15))
    print('hit distance km',np.percentile(dist[e]/1e3,[0,50,100]))
