# bis.py <197 takes> <SP>: floor level at 6.25 m and 7.75 m (Chebyshev) and the step, by commit of #191's branch.
import sys,os,json,numpy as np
from PIL import Image
K,SP=sys.argv[1:3]; sys.path.insert(0,'docs/research/issue-189/tools')
from readout import decode
W=np.array([.2126,.7152,.0722]); C='main 245e63b5c 065a98bc0 d1912b142 c4f416798 829327e27 e52dc3dfe 8c09f1704 6d44fdb96 2294c9c1a 88e5ef48d head'.split()
for sc,up,cols in (('orbitcabin',(0,1),((0,.2),(.2,.4),(.4,.6))),('cabin',(0,1),((.2,.4),(.4,.6))),('deck',(1,0),((0,.2),(.4,.6),(.8,1)))):
    r1=decode(f'{K}/g/{sc}-o-r1.png'); n=decode(f'{K}/g/{sc}-o-r6.png')[...,:2]*2-1; h,w=r1.shape[:2]; ch=r1[...,2]*32
    yy,xx=np.mgrid[0:h,0:w]; fl=(np.abs(n-np.array(up,float)).max(axis=2)<.15)&(yy>h*.45)
    print(sc,cols,' near far step')
    for c in C:
        p={'main':f'{K}/f/{sc}-m','head':f'{K}/f/{sc}-o'}.get(c,f'{SP}/band/bis/{sc}-{c}')
        if not os.path.exists(p+'.png') or not os.path.exists(p+'.exit'): continue
        I=np.asarray(Image.open(p+'.png').convert('RGB'),float)@W
        try: st=json.load(open(p+'/exposure.json'))[-1]['stops']
        except Exception: st=float('nan')
        o=[]
        for lo,hi in cols:
            m=fl&(xx>=lo*w)&(xx<hi*w); a,b=[np.median(I[m&(np.abs(ch-q)<.25)]) for q in (6.25,7.75)]; o.append('%5.0f %5.0f %+6.1f'%(a,b,b-a))
        print(f'  {c:10s} {st:+.3f}  ','  |  '.join(o))
