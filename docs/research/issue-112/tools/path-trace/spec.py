# spec.py <samples> <scene>...: the traced light of each rough pixel's lobe at every 4th pixel, saved as spec-<scene>.npy (180 x 320 x 4).
import sys,os; sys.path.insert(0,os.path.dirname(os.path.abspath(__file__)))
from common import *
import time
for sc in sys.argv[2:]:
    d=Dump(sc); sp=np.fromfile(f'{d.D}/spec-023.bin',np.float32).reshape(H,W,4); print(sc,'codes',sp.min((0,1)),sp.max((0,1)))
    r=np.clip(sp[...,1]/(255 if sp[...,1].max()>1.5 else 1),.045,1); ys,xs=np.mgrid[2:H:4,2:W:4]
    print(' roughness quantiles',np.quantile(r[d.dist>0],[.05,.25,.5,.75,.95]).round(2),'metal mean',sp[...,0].mean())
    P=np.concatenate([points(d,ys,xs),r[ys,xs].reshape(-1,1)],-1); t=time.time()
    o=trace(sc,'spec',P,'spec',sys.argv[1]).reshape(180,320,4); np.save(f'{PT}/spec-{sc}.npy',o); np.save(f'{PT}/rough-{sc}.npy',r[ys,xs])
    l=o[...,:3]@LUM; print(' time %.0f s'%(time.time()-t),'mean',l.mean(),'median rel err',np.median((o[...,3]/np.maximum(l,1e-9))[l>0]))
