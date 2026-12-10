# hue.py <scratch> <png>...: display level (luminance) and R/B (linear) of each metal strip in the middle band
import sys,os,numpy as np; from PIL import Image
S=sys.argv[1]; sys.path.insert(0,S+'/pt')
from readout import decode
r=decode(f'{S}/ro-out/row-volume-2.png')[...,0]; metal=decode(f'{S}/ro-out/row-volume-4.png')[...,0]>.45
h,w=r.shape; yy,xx=np.mgrid[0:h,0:w]; L=np.array([.2126,.7152,.0722])
for name,lo,hi in (('strips',.69,.72),('spheres',.33,.44)):
  M=[(yy>lo*h)&(yy<hi*h)&metal&(np.abs(r-i/10)<.04) for i in range(2,10)]
  print(name,'roughness 0.2 to 0.9')
  for f in sys.argv[2:]:
    I=np.asarray(Image.open(f).convert('RGB'),float); D=decode(f)
    print(f'  {os.path.basename(f):12s} level',' '.join(f'{(I[m]@L).mean():5.0f}' for m in M),'  R/B',' '.join(f'{D[m].mean(0)[0]/D[m].mean(0)[2]:.2f}' for m in M))
