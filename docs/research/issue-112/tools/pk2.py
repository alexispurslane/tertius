import sys,glob,re,numpy as np; from PIL import Image
S=sys.argv[1]
def ld(v):
    fs=sorted(glob.glob(f'{S}/walk-{v}/cockpit-*.png')); n=[int(re.search(r'(\d+)\.png',f)[1]) for f in fs]
    t=np.array([np.asarray(Image.open(f).convert('L').resize((32,18),Image.BOX),float) for f in fs]); c=np.diff(t,axis=0)
    s=np.zeros_like(t); s[1:-2]=c[1:-1]-(c[:-2]+c[2:])/2; return n,t,s   # s[i] = change i->i+1 less its neighbors' mean
D={v:ld(v) for v in ('volume','map','map-scaled','map-darkened')}
n,a,sa=D['volume']; print('frames',n[0],n[-1],len(n),'gaps',[x for x,y in zip(n,n[1:]) if y!=x+1])
for v in ('map','map-scaled','map-darkened'):
    _,b,sb=D[v]; e=np.abs(sb)-np.abs(sa)
    print(v,'steps over 3 levels beyond base',int((e>3).sum()),'| base beyond it',int((e<-3).sum()))
    for lab,E,sg in (('worse',e,1),('better',-e,1)):
        seen=0
        for k in np.argsort(E.ravel())[::-1][:6]:
            f,y,x=np.unravel_index(k,E.shape); lo=max(f-2,0); print(f'  {lab} {n[f]}->{n[f+1]} x{x} y{y} {E[f,y,x]:.1f} base',a[lo:f+4,y,x].round(),v,b[lo:f+4,y,x].round())
