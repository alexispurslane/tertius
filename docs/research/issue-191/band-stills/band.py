# band.py <197 takes> <SP>: the display level (Rec. 709 luma, 0 to 255) of each kind of surface by Chebyshev distance
# from the camera, main and the branch, and the step over the hand-over band (6.0-6.5 m against 7.5-8.0 m).
import sys,numpy as np
from PIL import Image
K,SP=sys.argv[1:3]; sys.path.insert(0,'docs/research/issue-189/tools')
from readout import decode
W=np.array([.2126,.7152,.0722])
def load(p,size):
    im=Image.open(p).convert('RGB')
    return np.asarray(im if im.size==size else im.resize(size,Image.BOX),float)@W
film={'m':f'{SP}/ac5-exact/film-main/cockpit-000030.png','o':f'{SP}/blend2/film-head2/cockpit-000030.png'}
for sc,up in (('orbitcabin',(0,1,0)),('cabin',(0,1,0)),('deck',(1,0,0)),('w30',(0,1,0))):
    d=f'{K}/w30' if sc=='w30' else f'{K}/g'
    r1=decode(f'{d}/{sc}-o-r1.png'); n=decode(f'{d}/{sc}-o-r6.png')[...,:2]*2-1
    h,w=r1.shape[:2]; ch=r1[...,2]*32
    I={v:load(film[v] if sc=='w30' else f'{K}/g/{sc}-{v}.png',(w,h)) for v in 'mo'}
    yy,xx=np.mgrid[0:h,0:w]
    U=np.array(up[:2],float); ups=n@U
    floor=(np.abs(n-U).max(axis=2)<.15)&(yy>h*.45)
    kinds={'floor':floor}
    for side,s in (('left wall',1),('right wall',-1)):
        if up[0]==0: kinds[side]=(np.abs(n[...,1])<.35)&((xx<w*.45) if s==1 else (xx>w*.55))&~floor
    if up[0]==0: kinds['ceiling']=(n[...,1]<-.7)&(yy<h*.5)
    print(f'== {sc} {w}x{h}')
    for k,m0 in kinds.items():
        for lo,hi in ((0,.2),(.2,.4),(.4,.6),(.6,.8),(.8,1)):
            m1=m0&(xx>=lo*w)&(xx<hi*w); row={v:[] for v in 'mo'}; ok=True; bins=np.arange(5.25,9.3,.5)
            for b in bins:
                m=m1&(np.abs(ch-b)<.25)
                for v in 'mo': row[v].append(np.median(I[v][m]) if m.sum()>=60 else np.nan)
            a=[row[v][5]-row[v][2] for v in 'mo'] # 7.75 against 6.25
            if np.isnan(a).any(): continue
            print(f' {k:10s} x {lo:.1f}-{hi:.1f}  step main {a[0]:+6.1f}  191 {a[1]:+6.1f}   | main',' '.join('%4.0f'%q for q in row['m']),'| 191',' '.join('%4.0f'%q for q in row['o']))
