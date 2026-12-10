# band4.py: the step over the hand-over band by parts of the picture's width, as #191's band.py (docs/research/issue-191/band-stills), for main,
# #191's branch, A eye only and its ceiling, all at the base's settled exposure. Step: the median level at 7.5 to 8 m minus that at 6 to 6.5 m.
# Edge: the largest change of the median level over any 0.5 m from 5.5 to 8.5 m, minus the mean change per 0.5 m over that range.
import sys,os; sys.path.insert(0,os.environ['S']+'/pt'); from common import *
from PIL import Image
for sc,(K,*_) in SC.items():
    r1=decode(f'{K}/{sc}-o-r1.png'); n=decode(f'{K}/{sc}-o-r6.png')[...,:2]*2-1; h,w=r1.shape[:2]; ch=r1[...,2]*32; yy,xx=np.mgrid[0:h,0:w]
    I=[np.asarray(Image.open(f'{S}/takes/ceil/{sc}-{f}').convert('RGB').resize((w,h),Image.BOX),float)@LUM for f in ('m.png','o.png','n.png','c.mean.png')]
    fl=(np.abs(n-np.array([0,1.])).max(axis=2)<.15)&(yy>h*.45)
    kinds={'floor':fl,'left wall':(np.abs(n[...,1])<.35)&(xx<w*.45)&~fl,'right wall':(np.abs(n[...,1])<.35)&(xx>w*.55)&~fl,'ceiling':(n[...,1]<-.7)&(yy<h*.5)}
    print(sc,'| step: main 191 A-eye ceiling | edge: main 191 A-eye ceiling')
    for k,m0 in kinds.items():
        for lo in (0,.2,.4,.6,.8):
            m1=m0&(xx>=lo*w)&(xx<(lo+.2)*w); M=[m1&(np.abs(ch-b)<.25) for b in np.arange(5.75,8.8,.5)]
            if min(m.sum() for m in M[1:5])<60: continue
            q=np.array([[np.median(i[m]) if m.sum()>=60 else np.nan for m in M] for i in I]); g=np.diff(q,axis=1); e=[v[np.nanargmax(np.abs(v-np.nanmean(v)))]-np.nanmean(v) for v in g]
            print(f'  {k:10s} {lo:.1f}-{lo+.2:.1f} |',' '.join('%+6.1f'%v for v in q[:,4]-q[:,1]),'|',' '.join('%+6.1f'%v for v in e))
