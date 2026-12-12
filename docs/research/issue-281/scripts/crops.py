# crops.py <scratch> <out>: side-by-side crops of the edge and contact, left to right: [pt], ray mean, current, rays, A, B.
import numpy as np, sys, os
sys.path.insert(0, sys.argv[1]); from png import *
out=sys.argv[2]; W,H=640,360
def load(k,r):
    p=f'{out}/edge/{k}-{r}.f32'
    return np.fromfile(p,dtype=np.float32).reshape(H,W) if os.path.exists(p) else None
for r in [77,97]:
    rough=r/255; w=np.clip((0.5-rough)/0.35,0,1)
    imgs=[load('pt',r),load('truth',r),load('current',r),load('rays',r),None,load('split',r)]
    imgs[4]=w*imgs[3]+(1-w)*imgs[2]
    tiles=[]
    for im in imgs:
        if im is None: continue
        c=im[182:302,200:400]
        white=np.median(im[260:290,330:380])   # the bright side of the edge band
        t=(np.clip(c/(1.25*white),0,1)**(1/2.2)*255+0.5).astype(np.uint8); t=np.repeat(np.repeat(t,3,0),3,1); tiles.append(t); tiles.append(np.full((t.shape[0],6),255,np.uint8))
    img=np.concatenate(tiles[:-1],1)
    write_png(f'{out}/crops-{r}.png', np.repeat(img[:,:,None],3,2))
    print(f'{out}/crops-{r}.png', len(tiles)//2, 'tiles')
