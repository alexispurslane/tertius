# pk4.py <base folder> <new folder>...: steps of 32x18 tiles in the walk. A step = the change i->i+1 less the mean change of the frames beside it.
import sys,glob,re,numpy as np; from PIL import Image
def ld(d):
    fs=sorted(glob.glob(f'{d}/cockpit-*.png')); n=[int(re.search(r'(\d+)\.png',f)[1]) for f in fs]
    t=np.array([np.asarray(Image.open(f).convert('L').resize((32,18),Image.BOX),float) for f in fs]); c=np.diff(t,axis=0)
    s=np.zeros_like(t); s[1:-2]=c[1:-1]-(c[:-2]+c[2:])/2; return n,t,s
n,a,sa=ld(sys.argv[1])
for d in sys.argv[2:]:
    _,b,sb=ld(d); e=np.abs(sb)-np.abs(sa)
    print(d.split('/')[-1],'steps over 3 beyond base',int((e>3).sum()),'| base beyond it',int((e<-3).sum()),'| largest step',np.abs(sb).max().round(1),'base',np.abs(sa).max().round(1))
    for f in (85,105): 
        i=n.index(f); y,x=np.unravel_index(np.abs(sb[i]).argmax(),sb[i].shape); y2,x2=np.unravel_index(np.abs(sa[i]).argmax(),sa[i].shape)
        print(f'  {f}->{f+1}: largest new {abs(sb[i]).max():.1f} at x{x} y{y}, base {abs(sa[i]).max():.1f} at x{x2} y{y2}; largest beyond base {e[i].max():.1f}')
    for lab,E in (('worse',e),('better',-e)):
        for k in np.argsort(E.ravel())[::-1][:8]:
            f,y,x=np.unravel_index(k,E.shape); lo=max(f-2,0); print(f'  {lab} {n[f]}->{n[f+1]} x{x} y{y} {E[f,y,x]:.1f} base',a[lo:f+4,y,x].round(),'new',b[lo:f+4,y,x].round())
    pf=(e>3).sum((1,2)); print('  frames with most:',[(n[i],int(pf[i])) for i in np.argsort(pf)[::-1][:8]])
