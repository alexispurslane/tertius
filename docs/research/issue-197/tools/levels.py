# levels.py <takes>: the floor row's indirect diffuse light in levels of 255 (Rec. 709 luma of the picture with the
# indirect diffuse light alone, read 8, at the settled exposure of #191's branch), and the level that the reference gives.
# The reference's level comes from the scene's own pairs of light and level over all builds at the same distance (the paint
# is the same), through a monotone curve: log-log interpolation, extended at its end slopes.
import sys,numpy as np; from readout import decode; from PIL import Image
K=sys.argv[1]; names='oanb'; W=np.array([.2126,.7152,.0722])
for sc,g,N,lo,hi,x0,x1 in (('orbitcabin',6,(0,1,0),1.4,1.9,.4,.4),('cabin',0,(0,1,0),1.3,2.6,.42,.42),('deck',0,(1,0,0),2.4,2.9,.47,.47),('handoff540',0,(0,1,0),2.2,2.8,.2,.4)):
    N=np.array(N,float); dec=lambda v:2**((v-.5)*16-g)
    R={v:decode(f'{K}/{sc}-{v}-r1.png') for v in names}
    p=(decode(f'{K}/{sc}-o-r4.png')-.5)*64; f=decode(f'{K}/{sc}-o-r5.png')*2; n=decode(f'{K}/{sc}-o-r6.png')[...,:2]*2-1
    p=np.round((p-f)/2)*2+f; h,w=p.shape[:2]; yy,xx=np.mgrid[0:h,0:w]; cx=(x1+(x0-x1)*yy/h)*w
    on=(np.abs(xx-cx)<14)&(np.abs(n-N[:2]).max(axis=2)<.12)&(-(p@N)>lo)&(-(p@N)<hi); ch=R['o'][...,2]*32
    I={}
    for v in names:
        im=Image.open(f'{K}/{sc}-{v}-r8.png').convert('RGB')
        if im.size!=(w,h): im=im.resize((w,h),Image.BOX)
        I[v]=np.asarray(im,float)@W
    print(sc,'\n cheb |  191 A-full A-eye   B | reference | error: 191 A-full A-eye   B | reference from inside the box')
    for b in (3,5,7,8,9,10,11,13,16):
        m=on&(np.abs(ch-b)<.25)
        try: i=decode(f'{K}/ref-{sc}-{b}.png')
        except FileNotFoundError: continue
        if m.sum()<8: continue
        top=i[i.shape[0]-28:i.shape[0]-4,100:-100].reshape(-1,3); a,q,_=[dec(v) for v in np.median(top,axis=0)]
        E=np.array([dec(np.mean(R[v][...,0][m])) for v in names]); L=np.array([np.mean(I[v][m]) for v in names])
        o=np.argsort(E); x=np.log(E[o]); y=np.log(np.maximum(L[o],.2)); t=np.log(a)
        if x[0]<=t<=x[-1]: ref=np.exp(np.interp(t,x,y)); tag=' '
        else: j=0 if t<x[0] else -1; ref=min(255,np.exp(y[j]+(t-x[j])*.45)); tag='~'
        print('%5d | '%b,' '.join('%5.0f'%v for v in L),' | %s%4.0f | '%(tag,ref),' '.join('%+5.0f'%(v-ref) for v in L),' | %3.0f%%'%(100*q/a))
