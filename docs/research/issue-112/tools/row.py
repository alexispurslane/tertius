# row.py <work folder>: the mean display level and the mean indirect specular light (scene units) of each metal sphere and floor strip of roughness 0 to 1.
import sys,os,numpy as np
from PIL import Image
S=sys.argv[1]; sys.path.insert(0,S+'/pt')
from readout import decode
L=np.array([.2126,.7152,.0722]); r=decode(f'{S}/ro-out/row-volume-2.png')[...,0]; metal=decode(f'{S}/ro-out/row-volume-4.png')[...,0]>.45+.0
h,w=r.shape; yy,xx=np.mgrid[0:h,0:w]; b=4.25
print('metal share',metal.mean())
for name,reg in (('spheres',(yy>.33*h)&(yy<.44*h)),('strips',(yy>.64*h)&(yy<.775*h))):
    M=[reg&metal&(np.abs(r-i/10)<.04) for i in range(11)]; print(name,'pixels',[int(m.sum()) for m in M])
    for v in ('rays','volume','map','map-scaled','map-darkened','dark0.4','dark0.3'):
        f=f'{S}/st/row-rays.png' if v=='rays' else f'{S}/st/rowheld-{v}.png'
        if not os.path.exists(f): continue
        I=np.asarray(Image.open(f).convert('RGB'),float)@L; print(f'  {v:13s} level',' '.join(f'{I[m].mean():6.1f}' for m in M),end='')
        q=f'{S}/ro-out/row-{v}-1.png'
        print('   specular '+' '.join(f'{(2**((decode(q)[...,1][m]-.5)*16-b)).mean():.4f}' for m in M) if os.path.exists(q) else '')
