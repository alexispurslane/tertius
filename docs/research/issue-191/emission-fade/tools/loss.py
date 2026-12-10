import sys, numpy as np
from PIL import Image
O=sys.argv[1]
def L(p):
    a=np.asarray(Image.open(p).convert('RGB'),dtype=np.float64); return 0.2126*a[...,0]+0.7152*a[...,1]+0.0722*a[...,2]
for s in ('deck','cabin'):
    b=L(f'{O}/{s}-k0-held.png')
    for k in (1,2):
        d=L(f'{O}/{s}-k{k}-held.png')-b
        h=d.shape[0]
        print(f'{s} k{k}: frame mean {b.mean():.2f} -> {b.mean()+d.mean():.2f} levels, change {d.mean():+.3f}, bottom half {d[h//2:].mean():+.3f}, p1 {np.percentile(d,1):+.1f}, p99 {np.percentile(d,99):+.1f}, max |d| {abs(d).max():.0f}')
