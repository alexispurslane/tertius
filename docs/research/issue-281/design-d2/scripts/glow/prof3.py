import numpy as np, sys
S=sys.argv[1]
def load(f): return np.fromfile(f,np.float32).reshape(360,640,4)[...,:3]
def lum(a): return a@np.array([0.2126,0.7152,0.0722],np.float32)
for r in ('26','51'):
    I={n:lum(load(f'{S}/{n}/r{r}/walk.raw')) for n in ('main','head','ring25')}
    if r=='26': I['notail']=lum(load(f'{S}/notail/r26/walk.raw'))
    I['pt']=lum(load(f'{S}/pt-r{r}.raw'))
    print('roughness', int(r)/255)
    for y0,y1 in ((240,280),(290,330)):
        e=I['pt'][y0:y1].mean(0); inside=np.where(e>0.5*e.max())[0]; L,R=inside.min(),inside.max()
        print(f' rows {y0}-{y1}, reflection {L}..{R}')
        for n,a in I.items():
            p=a[y0:y1].mean(0)
            def side(d0,d1): return (p[L-d1:L-d0].mean()+p[R+d0:R+d1].mean())/2
            print(f'  {n:6} ' + ' '.join(f'{side(d0,d1):.5f}' for d0,d1 in ((3,10),(10,30),(30,60),(60,100),(100,150))) + f'  inside {p[L+5:R-5].mean():.4f}')
