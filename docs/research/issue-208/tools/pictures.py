# The base (left) beside the same frame with its indirect diffuse light replaced by the path-traced one of all bounces (right).
from common import *
from PIL import Image
RIGHT={'orbitcabin':-1.6} # the traced side's own exposure, where the base's would show it white
for sc in ('orbitcabin','w30','cabin'):
    d=Dump(sc); u=np.fromfile(f'{d.D}/cache-023.bin','<u4').reshape(H,W,4); f21=lambda q:(q<<np.uint32(10)).view('<f4').astype(float); x,y=u[...,0],u[...,1]; dif=np.stack([f21(x&0x1fffff),f21((x>>21)|((y&0x3ff)<<11)),f21((y>>10)&0x1fffff)],-1)
    yy,xx=np.mgrid[0:H:2,0:W:2]; env={'SUNFAR':'1'} if sc=='orbitcabin' else {}; o=trace(sc,'img',points(d,yy.ravel(),xx.ravel()),'pics',4096 if sc=='orbitcabin' else 256,**env).reshape(H//2,W//2,6)[...,:3]
    s=(slice(None,None,2),)*2; ok=d.dist[s]>0; b=d.hdr[s]; t=np.where(ok[...,None],b-dif[s]+d.base[s]*o,b); sh=2**EXP[sc]; a=np.hstack([tone(b,sh),np.full((H//2,8,3),255,np.uint8),tone(t,2**RIGHT.get(sc,EXP[sc]))]); Image.fromarray(a).resize((a.shape[1]*3//2,a.shape[0]*3//2),Image.LANCZOS).save(f'{PT}/pic-{sc}.png'); print(sc,'done')
