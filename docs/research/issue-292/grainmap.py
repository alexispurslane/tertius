# grainmap.py <a> <b> <out.png> <first>: per-pixel grain (|luma - 5x5 box mean|) and flicker (|second difference over frames|)
# of two films, averaged over frames, and their difference b - a as a picture (red = b grainier), with stats by region.
import sys, subprocess, json
import numpy as np
def size(p):
    s=json.loads(subprocess.run(['ffprobe','-v','error','-select_streams','v:0','-show_entries','stream=width,height','-of','json',p],capture_output=True,text=True).stdout)['streams'][0]; return s['width'],s['height']
def film(p):
    W,H=size(p); raw=subprocess.run(['ffmpeg','-v','error','-i',p,'-vf','format=gray','-f','rawvideo','-'],capture_output=True).stdout
    return np.frombuffer(raw,np.uint8).reshape(-1,H,W)
def box5(a):
    p=np.pad(a,2,mode='edge'); c=np.pad(np.cumsum(np.cumsum(p,0),1),((1,0),(1,0)))
    return (c[5:,5:]-c[:-5,5:]-c[5:,:-5]+c[:-5,:-5])/25
first=int(sys.argv[4])
maps=[]
for p in sys.argv[1:3]:
    v=film(p)[first:]; g=np.zeros(v.shape[1:]); fl=np.zeros(v.shape[1:]); prev=[]
    for i,f in enumerate(v):
        f=f.astype(np.float32); g+=np.abs(f-box5(f))
        prev.append(f); prev=prev[-3:]
        if len(prev)==3: fl+=np.abs(prev[2]-2*prev[1]+prev[0])
    maps.append((g/len(v), fl/(len(v)-2), v.astype(np.float32).mean(0)))
(ga,fa,la),(gb,fb,lb)=maps
H,W=ga.shape
for name,a,b in (('grain',ga,gb),('flicker',fa,fb)):
    print(name)
    for r0 in range(0,8):
        y0,y1=r0*H//8,(r0+1)*H//8
        row=' '.join(f'{(b[y0:y1,c*W//8:(c+1)*W//8].mean()-a[y0:y1,c*W//8:(c+1)*W//8].mean()):+6.3f}' for c in range(8))
        print(f'  rows {y0:4d}-{y1:4d}: {row}')
d=gb-ga; k=np.percentile(np.abs(d),99)
from PIL import Image
img=np.zeros((H,W,3),np.uint8); base=np.clip(la*0.5,0,255)
img[...,0]=np.clip(base+np.clip(d/k,0,1)*255,0,255); img[...,1]=base; img[...,2]=np.clip(base+np.clip(-d/k,0,1)*255,0,255)
Image.fromarray(img).save(sys.argv[3]); print('scale (levels at full red/blue)',k)
