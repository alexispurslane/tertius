# rowD.py <takes> <scene> <P3> <nx,ny,nz> <height of eye min> <max> <x0> <x1> <names> [points.txt]
# The floor row: pixels with the floor's normal and height inside the image columns x0..x1 (fractions, along a path from bottom
# x0 to top x1). Prints the median per 0.5 m of Chebyshev distance.
import sys,numpy as np; from readout import decode
K,sc,g=sys.argv[1],sys.argv[2],float(sys.argv[3]); N=np.array([float(v) for v in sys.argv[4].split(',')]); lo,hi,x0,x1=map(float,sys.argv[5:9]); names=sys.argv[9].split(',')
dec=lambda v:2**((v-.5)*16-g)
R={v:decode(f'{K}/{sc}-{v}-r1.png') for v in names}
p=(decode(f'{K}/{sc}-o-r4.png')-.5)*64; f=decode(f'{K}/{sc}-o-r5.png')*2; n=decode(f'{K}/{sc}-o-r6.png')[...,:2]*2-1
p=np.round((p-f)/2)*2+f; h,w=p.shape[:2]
yy,xx=np.mgrid[0:h,0:w]; cx=(x1+(x0-x1)*yy/h)*w
on=(np.abs(xx-cx)<14)&(np.abs(n-N[:2]).max(axis=2)<.12)&(-(p@N)>lo)&(-(p@N)<hi)
ch=R[names[0]][...,2]*32; pts=[]
print(sc); print(' cheb    place                 px   eye map  '+'  '.join(f'{v:>7}' for v in names))
for b in list(np.arange(2,13,.5))+list(range(13,26)):
    m=on&(np.abs(ch-b)<.25)
    if m.sum()<8: continue
    q=np.median(p[m],axis=0); vals=[dec(np.mean(R[v][...,0][m])) for v in names]
    print('%5.1f %6.2f %6.2f %6.2f %6d %8.4f  '%((b,)+tuple(q)+(m.sum(),dec(np.mean(R[names[0]][...,1][m])))),'  '.join('%7.4f'%v for v in vals)); pts.append((b,*q,dec(np.mean(R[names[0]][...,1][m])),*vals))
if len(sys.argv)>10: np.savetxt(sys.argv[10],np.array(pts),fmt='%.5f')
