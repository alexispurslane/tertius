# housing.py: the lamp housings at the upper left of the walk's frame 30, dark in the base and bright with design C, against the tracer. Luma levels at the base's exposure.
from common import *
from PIL import Image
G=os.environ['S']; sc='w30'; ev=2.680; d=Dump(sc); u=np.fromfile(f'{d.D}/cache-023.bin','<u4').reshape(H,W,4); f21=lambda q:(q<<np.uint32(10)).view('<f4').astype(float); x,y=u[...,0],u[...,1]
dif=np.stack([f21(x&0x1fffff),f21((x>>21)|((y&0x3ff)<<11)),f21((y>>10)&0x1fffff)],-1); rng=np.random.default_rng(2)
I=[np.asarray(Image.open(f).convert('RGB').resize((W,H),Image.BOX),float) for f in (f'{G}/c208/w30-base.png',f'{G}/g208/w30-new-atbase.png')]
for n,(a,b,c,e) in dict(left_front=(.115,.03,.145,.06),left_side=(.15,.07,.17,.10),left_bottom=(.12,.085,.15,.12),right_front=(.265,.10,.285,.125),right_side=(.30,.12,.32,.16)).items():
    ys,xs=np.mgrid[int(e*0+b*H):int(e*H),int(a*W):int(c*W)]; ys,xs=ys.ravel(),xs.ravel(); s=rng.choice(len(ys),min(300,len(ys)),False); ys,xs=ys[s],xs[s]; k=d.dist[ys,xs]>0; ys,xs=ys[k],xs[k]
    o=trace(sc,'img',points(d,ys,xs),'hous',2048).reshape(-1,6)[:,:3]; t=tone(d.hdr[ys,xs]-dif[ys,xs]+d.base[ys,xs]*o,2**ev).astype(float)
    print(n,'dist %.1f'%np.median(d.dist[ys,xs]),'normal',np.median(d.n[ys,xs],0).round(2),'| base',np.median(I[0][ys,xs],0).round(),'C',np.median(I[1][ys,xs],0).round(),'traced',np.median(t,0).round(),'| E/pi traced',(o.mean(0)@LUM).round(3))
