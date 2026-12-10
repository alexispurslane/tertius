# border.py <wide-fade>: along #197's floor rows, the field alone (the outer grid's share held at 1), the map at the eye, the
# light that Now and B read, and #197's older reference (direct light and one bounce), by distance from the camera.
import sys,numpy as np; sys.path.insert(0,'docs/research/issue-189/tools')
from readout import decode
D=sys.argv[1]; G=D+'/from197'
ss=lambda t:(lambda t:t*t*(3-2*t))(np.clip(t,0,1))
for sc,g,N,lo,hi,x0,x1 in (('orbitcabin',6,(0,1,0),1.4,1.9,.4,.4),('cabin',0,(0,1,0),1.3,2.6,.42,.42),('deck',0,(1,0,0),2.4,2.9,.47,.47),('w30',0,(0,1,0),0,9,.42,.42)):
    N=np.array(N,float); dec=lambda v:2**((v-.5)*16-g); K=G+('/w30' if sc=='w30' else '/g'); t='walk30' if sc=='w30' else sc
    F=decode(f'{D}/s/{t}-field-r1.png'); p=(decode(f'{K}/{sc}-o-r4.png')-.5)*64; f=decode(f'{K}/{sc}-o-r5.png')*2; n=decode(f'{K}/{sc}-o-r6.png')[...,:2]*2-1
    p=np.round((p-f)/2)*2+f; h,w=p.shape[:2]
    if F.shape!=p.shape: print(sc,F.shape,p.shape); 
    if F.shape!=p.shape: 
        s=p.shape[0]/F.shape[0]; iy=(np.arange(F.shape[0])*s).astype(int); ix=(np.arange(F.shape[1])*s).astype(int); p=p[iy][:,ix]; n=n[iy][:,ix]; h,w=p.shape[:2]
    yy,xx=np.mgrid[0:h,0:w]; cx=(x1+(x0-x1)*yy/h)*w; cam=np.abs(p).max(axis=2)
    on=(np.abs(xx-cx)<14*w/1920)&(np.abs(n-N[:2]).max(axis=2)<.12)&(-(p@N)>lo)&(-(p@N)<hi)
    print(sc,'\n  m    field     map       now       B      reference')
    for d in np.arange(4,9.6,.25):
        m=on&(np.abs(cam-d)<.125)
        if m.sum()<8: continue
        a,e=dec(np.median(F[...,0][m])),dec(np.median(F[...,1][m])); wn=np.clip(7.5-d,0,1); wb=ss((8-d)/3); ref=''
        if d==int(d):
            try: i=decode(f'{K}/ref-{sc}-{int(d)}.png'); H=i.shape[0]; ref='%8.4f'%dec(np.median(i[H-28:H-4,100:-100,0]))
            except FileNotFoundError: pass
        print('%5.2f %8.4f %8.4f %8.4f %8.4f %s'%(d,a,e,wn*a+(1-wn)*e,wb*a+(1-wb)*e,ref))
