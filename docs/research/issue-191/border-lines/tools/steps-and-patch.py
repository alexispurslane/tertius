# popsnap.py's rule with steps.py's regions, plus the frame of "largest elsewhere", and the patch of patch-flips.png.
import sys,numpy as np
from PIL import Image
W=np.array([.2126,.7152,.0722]); snaps=[7,28,48,68,89]; near={f+k for f in snaps for k in (-1,0,1)}
R={'endL':(0.22,0.35,0.36,0.55),'endR':(0.64,0.35,0.78,0.55),'sideL':(0.02,0.3,0.2,0.7),'sideR':(0.8,0.3,0.98,0.7),'floor':(0.3,0.75,0.7,0.98)}
B=sys.argv[1]; P={}; T={}
for d in sys.argv[2:]:
    L=[np.asarray(Image.open(f'{B}/film-{d}/cockpit-{i:06d}.png').convert('RGB'),np.float64)@W for i in range(127)]
    h,w=L[0].shape
    P[d]=[l[576:676,332:428].mean() for l in L]
    for n,(x0,y0,x1,y1) in R.items():
        s=np.array([l[int(y0*h):int(y1*h),int(x0*w):int(x1*w)].mean() for l in L]); c=np.diff(s); st=np.zeros(127); st[1:-2]=np.abs(c[1:-1]-(c[:-2]+c[2:])/2)
        o=sorted((i for i in range(127) if i not in near),key=lambda i:-st[i])[:3]
        T[n,d]=f'{d:12s} {n:6s}'+' '.join(f'{max(st[f-1:f+2]):6.2f}' for f in snaps)+'   elsewhere '+', '.join(f'{st[i]:.2f}@{i}' for i in o)+f'   mean {s.mean():.2f}'
for n in R:
    for d in sys.argv[2:]: print(T[n,d])
print('patch 69..88')
for d in sys.argv[2:]: print(f'{d:12s}',' '.join(f'{v:5.1f}' for v in P[d][69:89]))
