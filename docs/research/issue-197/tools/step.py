# step.py: the finished picture's level (Rec. 709 luma, 0 to 255) along the floor row across the reach, per build, all at the base's settled exposure.
import sys,os; sys.path.insert(0,os.environ['S']+'/pt'); from common import *
from PIL import Image
P=lambda sc,v:f'{S}/takes/ceil/{sc}-{v}'+('.mean.png' if v in 'cl' else '.png')
for sc,(K,g,N,lo,hi,x0,x1) in SC.items():
    N=np.array(N,float); R=decode(f'{K}/{sc}-o-r1.png'); h,w=R.shape[:2]; ch=R[...,2]*32
    p=(decode(f'{K}/{sc}-o-r4.png')-.5)*64; fr=decode(f'{K}/{sc}-o-r5.png')*2; p=np.round((p-fr)/2)*2+fr; n=decode(f'{K}/{sc}-o-r6.png')[...,:2]*2-1
    yy,xx=np.mgrid[0:h,0:w]; print('\n'+sc,'size',w,h,'\n  m    main   base  A-eye ceiling  loses')
    I={v:np.asarray(Image.open(P(sc,v)).convert('RGB').resize((w,h),Image.BOX),float)@LUM for v in 'moncl'}
    for tag,m0 in (('floor',(np.abs(n-N[:2]).max(axis=2)<.12)&(-(p@N)>lo)&(-(p@N)<hi)),('ceiling',(np.abs(n+N[:2]).max(axis=2)<.12)&((p@N)>.5))):
        print(tag)
        for b in (4,5,5.5,6,6.5,7,7.5,8,8.5,9,10,12):
            m=m0&(np.abs(ch-b)<.12)&(np.abs(xx-x0*w)<w*.06)
            if m.sum()>20: print('%5.1f'%b,' '.join('%6.1f'%np.median(I[v][m]) for v in 'moncl'),m.sum())
