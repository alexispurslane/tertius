# The reference as a picture: the indirect and the direct light at every 4th pixel.   imgs.py <samples> <scene>...
from common import *
from PIL import Image
ns=sys.argv[1]
for sc in sys.argv[2:]:
    d=Dump(sc); ys,xs=np.mgrid[2:H:4,2:W:4]; o=trace(sc,'img',points(d,ys,xs),'img',ns).reshape(180,320,6); np.save(f'{PT}/img-{sc}.npy',o)
    b=d.base[ys,xs]; sh=2**EXP[sc]; eng=d.dd[ys,xs]
    row=np.hstack([tone(eng,sh),tone(b*o[...,3:],sh),tone(b*o[...,:3],sh)]); Image.fromarray(row).resize((1920,360),Image.NEAREST).save(f'{S}/ptimg-{sc}.png'); print(sc,'sum direct engine/tracer',(eng@LUM).sum(),((b*o[...,3:])@LUM).sum())
