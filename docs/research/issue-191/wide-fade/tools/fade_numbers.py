# fade_numbers.py <from197> <SP> <variant takes> [variants]: the two numbers of the wide fade, per scene, kind of surface and part of the width.
#   step    band.py's: the level (Rec. 709 luma, 0 to 255) at 7.75 m minus the level at 6.25 m, distances from the box's middle.
#   slope   the largest change over any 0.5 m between 4 and 9 m from the camera, signed, and the distance where it starts.
import sys,os,numpy as np
from PIL import Image
K,SP,S=sys.argv[1:4]; V=sys.argv[4].split(',') if len(sys.argv)>4 else ['now','nowc','A','B','C']
sys.path.insert(0,'docs/research/issue-189/tools')
from readout import decode
W=np.array([.2126,.7152,.0722])
def load(p,size):
    im=Image.open(p).convert('RGB'); return np.asarray(im if im.size==size else im.resize(size,Image.BOX),float)@W
for sc,up in (('orbitcabin',(0,1,0)),('cabin',(0,1,0)),('deck',(1,0,0)),('w30',(0,1,0))):
    d=f'{K}/w30' if sc=='w30' else f'{K}/g'; t='walk30' if sc=='w30' else sc
    r1=decode(f'{d}/{sc}-o-r1.png'); n=decode(f'{d}/{sc}-o-r6.png')[...,:2]*2-1; h,w=r1.shape[:2]; box=r1[...,2]*32
    p=(decode(f'{d}/{sc}-o-r4.png')-.5)*64; f=decode(f'{d}/{sc}-o-r5.png')*2; p=np.round((p-f)/2)*2+f
    cam=np.abs(p).max(axis=2)
    P={'main':f'{SP}/ac5-exact/film-main/cockpit-000030.png' if sc=='w30' else f'{K}/g/{sc}-m.png','197':f'{SP}/blend2/film-head2/cockpit-000030.png' if sc=='w30' else f'{K}/g/{sc}-o.png'}
    P.update({v:f'{S}/{t}-{v}.png' for v in V}); P={v:q for v,q in P.items() if os.path.exists(q)}
    I={v:load(q,(w,h)) for v,q in P.items()}
    yy,xx=np.mgrid[0:h,0:w]; U=np.array(up[:2],float)
    floor=(np.abs(n-U).max(axis=2)<.15)&(yy>h*.45); kinds={'floor':floor}
    if up[0]==0:
        kinds['left wall']=(np.abs(n[...,1])<.35)&(xx<w*.45)&~floor; kinds['right wall']=(np.abs(n[...,1])<.35)&(xx>w*.55)&~floor
        kinds['ceiling']=(n[...,1]<-.7)&(yy<h*.5)
    off=np.median((cam-box)[floor&(box>5)&(box<8)])
    print(f'== {sc} {w}x{h}  camera distance minus box distance on the floor, 5 to 8 m: {off:+.2f} m'); print('  now = #197\'s still:', 'now' in I and float(np.abs(I['now']-I['197']).max()))
    for k,m0 in kinds.items():
        for lo,hi in ((0,.2),(.2,.4),(.4,.6),(.6,.8),(.8,1)):
            m1=m0&(xx>=lo*w)&(xx<hi*w); A,B=[m1&(np.abs(box-q)<.25) for q in (6.25,7.75)]
            has=min(A.sum(),B.sum())>=60
            c=np.arange(4,9.01,.125); M=[m1&(np.abs(cam-q)<.125) for q in c]; ok=np.array([q.sum()>=40 for q in M])
            out=[]
            for v in I:
                if v=='197': continue
                L=np.array([np.median(I[v][q]) if o else np.nan for q,o in zip(M,ok)]); D=L[4:]-L[:-4]
                st='%+6.1f'%(np.median(I[v][B])-np.median(I[v][A])) if has else '   -  '
                if np.isnan(D).all(): out.append(f'{v} {st}'); continue
                i=np.nanargmax(np.abs(D)); out.append(f'{v} {st} {D[i]:+6.1f}@{c[i]:.2f}')
            if ok.sum()>8: print(f' {k:10s} {lo:.1f}-{hi:.1f} {"" if ok.all() else "(gaps)"}| '+' | '.join(out))
