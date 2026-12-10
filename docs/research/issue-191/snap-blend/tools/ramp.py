# Tool code (#191): the total change around each snap, per region and film, in levels of 255. A film is a folder of
# cockpit-*.png, and the regions are those of snap-steps/tools/steps.py.
#   ramp.py <snap frames comma list> <dir>...
# For a snap at frame f, the total change is the region's mean from frame f - 1 to frame f + 9, less the drift: the mean
# change per frame over the 5 frames before f - 1 and the 5 frames after f + 9, times the 10 frames between. So it counts
# a change whole, whether the film makes it in one frame or over the 8 frames of the snap blend.
import sys, glob, numpy as np
from PIL import Image
R={'end left':(0.22,0.35,0.36,0.55),'end right':(0.64,0.35,0.78,0.55),'side left':(0.02,0.3,0.2,0.7),'side right':(0.8,0.3,0.98,0.7),'floor':(0.3,0.75,0.7,0.98)}
snaps=[int(v) for v in sys.argv[1].split(',')]
print('film         region     '+' '.join(f'snap{f:>3d}' for f in snaps))
for d in sys.argv[2:]:
    s={r:[] for r in R}
    for f in sorted(glob.glob(f'{d}/cockpit-*.png')):
        l=np.asarray(Image.open(f).convert('RGB'),dtype=np.float64)@np.array([.2126,.7152,.0722]); h,w=l.shape
        for r,(x0,y0,x1,y1) in R.items(): s[r].append(l[int(y0*h):int(y1*h),int(x0*w):int(x1*w)].mean())
    for r in R:
        v=np.array(s[r]); out=[]
        for f in snaps:
            a=f-1; b=f+9; p=max(0,a-5); q=min(len(v)-1,b+5)
            drift=((v[a]-v[p])+(v[q]-v[b]))/((a-p)+(q-b)); out.append((v[b]-v[a])-drift*(b-a))
        print(f'{d.rstrip("/").rsplit("/",1)[1]:12s} {r:10s} '+' '.join(f'{x:7.2f}' for x in out))
