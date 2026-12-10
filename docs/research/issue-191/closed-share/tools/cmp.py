import numpy as np,sys
from PIL import Image,ImageDraw
F,S=sys.argv[1:3]; K=np.array([.2126,.7152,.0722])
L=lambda p:np.asarray(Image.open(p).convert('RGB'),float)@K
def blk(d,n=16): h,w=d.shape; return d[:h//n*n,:w//n*n].reshape(h//n,n,w//n,n).mean((1,3))
o=[]
for k in range(127):
    d=blk(L(f'{F}/film-new/cockpit-{k:06d}.png')-L(f'{S}/ac5-exact/film-var/cockpit-{k:06d}.png')); i=np.unravel_index(d.argmin(),d.shape); j=np.unravel_index(d.argmax(),d.shape)
    o.append((k,round(d.min(),1),(i[1]*16,i[0]*16),round(d.max(),1),(j[1]*16,j[0]*16),round(d.mean(),2)))
print('walk, 16 px blocks, new - 88e5ef48d; the darkest'); print(*sorted(o,key=lambda x:x[1])[:8],sep='\n'); print('the brightest'); print(*sorted(o,key=lambda x:-x[3])[:5],sep='\n'); print('every 10th'); print(*o[::10],sep='\n')
for s in ('deck','cabin'):
    for b in ('base','main'):
        d=L(f'{F}/{s}-new.png')-L(f'{F}/{s}-{b}.png'); q=blk(d); i=np.unravel_index(q.argmin(),q.shape); j=np.unravel_index(q.argmax(),q.shape); h,w=d.shape
        print(s,'new -',b,d.shape,'blocks min %.2f at %s max %.2f at %s'%(q.min(),(i[1]*16,i[0]*16),q.max(),(j[1]*16,j[0]*16)),'pixels |d|>2:',int((abs(d)>2).sum()),'3x3 regions',[[round(float(d[y*h//3:(y+1)*h//3,x*w//3:(x+1)*w//3].mean()),2) for x in range(3)] for y in range(3)])
