# refresh.py, run beside the films walk-main, walk-now2, walk-wide2 and their six-face twins (x6): the walk's steps that only the map's refresh makes. d = film with one face per frame minus the film with six
# faces per frame, per 32 x 18 tile; its step is popsnap.py's rule, so the camera's motion cancels.
import glob,numpy as np; from PIL import Image
def T(d):
    o=[]
    for f in sorted(glob.glob(d+'/*.png')):
        l=np.asarray(Image.open(f).convert('RGB'),float)@[.2126,.7152,.0722]; o.append(l.reshape(18,l.shape[0]//18,32,l.shape[1]//32).mean(axis=(1,3)))
    return np.array(o)
def st(t):
    c=np.diff(t,axis=0); s=np.zeros_like(t); s[1:-2]=c[1:-1]-(c[:-2]+c[2:])/2; return s
F={k:T(f'walk-{k}') for k in ('main','now2','now2x6','wide2','wide2x6')}
for a,b in (('now2','now2x6'),('wide2','wide2x6')):
    d=F[a]-F[b]; s=st(d); v=np.abs(s); o=np.argsort(v.ravel())[::-1][:10]
    print(a,'refresh steps over 2 levels:',(v>=2).sum(),'over 3:',(v>=3).sum(),'frames with one over 2:',(v>=2).any(axis=(1,2)).sum(),'mean |d|',np.abs(d).mean().round(3),'largest:',' '.join('%.1f@%d(%d,%d)'%(s.ravel()[k],*np.unravel_index(k,v.shape)) for k in o))
    if a=='now2': V=v
    else: print('  the same tiles and frames on now:',' '.join('%.1f'%V.ravel()[k] for k in o))
for k in F:
    v=np.abs(st(F[k])); print(f'{k:6s} all steps: over 2: {(v>=2).sum()}  over 5: {(v>=5).sum()}  over 10: {(v>=10).sum()}  mean {v.mean():.4f}')
a=np.abs(st(F['wide2'])); 
for k in ('now2','main'):
    b=np.abs(st(F[k])); n=lambda s:np.maximum(s,np.maximum(np.roll(s,1,0),np.roll(s,-1,0)))
    print('wide over',k,':',((a>=2)&(a>=n(b)+1.5)).sum(),'|',k,'over wide:',((b>=2)&(b>=n(a)+1.5)).sum())
