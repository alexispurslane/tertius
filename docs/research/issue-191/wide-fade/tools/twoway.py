# twoway.py <film a> <film b>: 32 x 18 tiles whose step (popsnap.py's rule) is at least 2 levels and 1.5 levels above the
# other film's step in the same tile within one frame, counted in both directions, with the largest of each.
import sys; A=sys.argv[1:]
import glob,numpy as np; from PIL import Image
def st(d):
    o=[]
    for f in sorted(glob.glob(d+'/*.png')):
        l=np.asarray(Image.open(f).convert('RGB'),float)@[.2126,.7152,.0722]; o.append(l.reshape(18,l.shape[0]//18,32,l.shape[1]//32).mean(axis=(1,3)))
    t=np.array(o); c=np.diff(t,axis=0); s=np.zeros_like(t); s[1:-2]=c[1:-1]-(c[:-2]+c[2:])/2; return np.abs(s)
n=lambda s:np.maximum(s,np.maximum(np.roll(s,1,0),np.roll(s,-1,0)))
a,b=map(st,A)
for x,y,p,q in ((a,b,*A),(b,a,*A[::-1])):
    e=np.where((x>=2)&(x>=n(y)+1.5),x-n(y),0); o=np.argsort(e.ravel())[::-1][:5]
    print(f'{p} over {q}: {(e>0).sum()} tile steps; largest excess',' '.join('%.1f@%d'%(e.ravel()[k],np.unravel_index(k,e.shape)[0]) for k in o if e.ravel()[k]>0))
