# final_pictures.py <folder of the base's stills> <folder of design C's stills>: per scene four pictures. Top: the base and design C, both at the base's settled exposure.
# Bottom: design C at its own settled exposure, and the base's frame with its indirect diffuse light replaced by the path-traced light of all bounces, at the base's exposure (the orbit cabin: -1.6 stops).
from common import *
from PIL import Image
B,C=sys.argv[1:3]; EV=dict(orbitcabin=-1.6,w30=2.680,cabin=-.016,deck=-3.166,handoff540=-6.221); w,h=800,450
for sc in sys.argv[3:]:
    d=Dump(sc); u=np.fromfile(f'{d.D}/cache-023.bin','<u4').reshape(H,W,4); f21=lambda q:(q<<np.uint32(10)).view('<f4').astype(float); x,y=u[...,0],u[...,1]; dif=np.stack([f21(x&0x1fffff),f21((x>>21)|((y&0x3ff)<<11)),f21((y>>10)&0x1fffff)],-1)
    yy,xx=np.mgrid[0:H:2,0:W:2]; env={'SUNFAR':'1'} if sc=='orbitcabin' else {}; o=trace(sc,'img',points(d,yy.ravel(),xx.ravel()),'finp',512,**env).reshape(H//2,W//2,6)[...,:3]
    s=(slice(None,None,2),)*2; ok=d.dist[s]>0; b=d.hdr[s]; t=tone(np.where(ok[...,None],b-dif[s]+d.base[s]*o,b),2**EV[sc])
    at=f'{C}/{sc}-new-atbase.png'; at=at if os.path.exists(at) else f'{C}/{sc}-new.png'
    I=[Image.open(f).convert('RGB').resize((w,h),Image.LANCZOS) for f in (f'{B}/{sc}-base.png',at,f'{C}/{sc}-new.png')]+[Image.fromarray(t).resize((w,h),Image.LANCZOS)]
    g=Image.new('RGB',(2*w+8,2*h+8),(255,255,255)); [g.paste(i,((k%2)*(w+8),(k//2)*(h+8))) for k,i in enumerate(I)]; g.save(f'{PT}/fin-{sc}.png'); print(sc,'done',flush=True)
