import sys, glob, numpy as np
from PIL import Image
R={'end left':(0.22,0.35,0.36,0.55),'end right':(0.64,0.35,0.78,0.55),'side left':(0.02,0.3,0.2,0.7),'side right':(0.8,0.3,0.98,0.7),'floor':(0.3,0.75,0.7,0.98)}
snaps=[7,28,48,68,89]
def series(d):
    lum=[]
    for f in sorted(glob.glob(f'{d}/cockpit-*.png')):
        a=np.asarray(Image.open(f).convert('RGB'),dtype=np.float64); lum.append(0.2126*a[...,0]+0.7152*a[...,1]+0.0722*a[...,2])
    out={}
    for n,(x0,y0,x1,y1) in R.items():
        s=np.array([l[int(y0*l.shape[0]):int(y1*l.shape[0]),int(x0*l.shape[1]):int(x1*l.shape[1])].mean() for l in lum])
        c=np.diff(s); st=np.zeros(len(s)); st[1:-2]=np.abs(c[1:-1]-(c[:-2]+c[2:])/2); out[n]=(s,st)
    return out
films={n:series(p) for n,p in [a.split('=') for a in sys.argv[1:]]}
print('largest step at any snap, per region')
print('| Region | '+' | '.join(films)+' |'); print('|---|'+'---|'*len(films))
for r in R:
    print(f'| {r} | '+' | '.join(f"{max(max(st[i] for i in (k-1,k,k+1)) for k in snaps):.2f}" for st in [f[r][1] for f in films.values()])+' |')
for n,f in films.items():
    s,st=f['end right']; print(n,'end right around 28:',' '.join(f'{i}:{s[i]:.1f}/{st[i]:.2f}' for i in range(25,33)))
