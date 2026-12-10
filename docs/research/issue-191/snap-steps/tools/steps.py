# steps.py <dir> : per-frame step (popsnap's rule) for each region; prints frames whose step > thr
import sys, glob, numpy as np
from PIL import Image
R={'endL':(0.22,0.35,0.36,0.55),'endR':(0.64,0.35,0.78,0.55),'sideL':(0.02,0.3,0.2,0.7),'sideR':(0.8,0.3,0.98,0.7),'floor':(0.3,0.75,0.7,0.98)}
thr=float(sys.argv[2]) if len(sys.argv)>2 else 2.0
files=sorted(glob.glob(f'{sys.argv[1]}/cockpit-*.png'))
lum=[]
for f in files:
    a=np.asarray(Image.open(f).convert('RGB'),dtype=np.float64)
    lum.append(0.2126*a[...,0]+0.7152*a[...,1]+0.0722*a[...,2])
for n,(x0,y0,x1,y1) in R.items():
    s=np.array([l[int(y0*l.shape[0]):int(y1*l.shape[0]),int(x0*l.shape[1]):int(x1*l.shape[1])].mean() for l in lum])
    c=np.diff(s); st=np.zeros(len(s)); st[1:-2]=np.abs(c[1:-1]-(c[:-2]+c[2:])/2)
    print(n, ' '.join(f'{i}:{v:.1f}' for i,v in enumerate(st) if v>thr))
