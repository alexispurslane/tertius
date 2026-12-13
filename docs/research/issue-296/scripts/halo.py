import numpy as np,sys
C=sys.argv[1]; W,H=640,360
win=np.fromfile(f'{C}/out-m/lamp-windows.u8',dtype=np.uint8).reshape(H,W)
def lum(p):
    a=np.fromfile(p,dtype=np.float32).reshape(H,W,4); return 0.2126*a[...,0]+0.7152*a[...,1]+0.0722*a[...,2]
print('roughness kind lamp: main px/energy | fix own-mask px/energy | fix on main mask energy, change')
for r in (26,51,97):
  for kind in ('still','walk'):
    Lm=lum(f'{C}/out-m/door-r{r}-{kind}.raw'); Lf=lum(f'{C}/out-f/door-r{r}-{kind}.raw')
    for lamp in (1,2):
        w=win==lamp
        hm=w&(Lm>0.1*Lm[w].max()); hf=w&(Lf>0.1*Lf[w].max())
        em=Lm[hm].sum(); ef=Lf[hf].sum(); efm=Lf[hm].sum()
        print(f'r{r/255:.2f} {kind:5s} lamp{lamp}: {hm.sum():4d} {em:9.2f} | {hf.sum():4d} {ef:9.2f} ({100*(ef/em-1):+.2f}%) | {efm:9.2f} ({100*(efm/em-1):+.2f}%)  peak m {Lm[w].max():.3f} f {Lf[w].max():.3f}')
