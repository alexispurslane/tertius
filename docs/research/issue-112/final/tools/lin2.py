# lin.py <scratch> <region>...: linear indirect specular radiance, means over floor and wall regions and blocks of frames. The rays' grains count whole.
import sys,numpy as np
S=sys.argv[1]; sys.path.insert(0,S+'/pt')
from readout import decode
E=lambda a:2.0**((a-.5)*16-4)
R={'floor near (x .4-.6 y .88-.98)':(.4,.88,.6,.98),'floor left (x .2-.3 y .9-.98)':(.22,.9,.3,.98),'floor right':(.7,.9,.78,.98),'floor mid (x .36-.44 y .6-.7)':(.36,.6,.44,.7),'wall left':(.05,.5,.15,.65),'wall right':(.85,.5,.95,.65),'ceiling':(.3,.05,.4,.15)}
B=[range(20,40,2),range(60,80,2),range(84,100,2),range(104,124,2)]
D={}
for v in ('rays','base','sphere','box','norm','dir','dirsphere'):
    for k,b in enumerate(B):
        A=np.array([E(decode(f'{S}/lin-{v}/cockpit-{f:06d}.png')[...,:]) for f in b]); D[v,k]=A
h,w=D['rays',0].shape[1:3]
print('indirect specular / (total light): frames 20-40 | 60-80 | 84-100 | 104-124; specular as a multiple of the rays, then the rays\' share of the total')
for n,(x0,y0,x1,y1) in R.items():
    s=np.s_[:,int(y0*h):int(y1*h),int(x0*w):int(x1*w)]
    r=[D['rays',k][s][...,1].mean() for k in range(4)]; t=[D['rays',k][s][...,2].mean() for k in range(4)]; hi=[(D['rays',k][s][...,1]>E(.97)).mean() for k in range(4)]
    print(n.ljust(32),'rays',' '.join(f'{x:.3f}' for x in r),'share',' '.join(f'{a/b:.2f}' for a,b in zip(r,t)),'clipped',max(hi).round(5))
    for v in ('base','sphere','box','norm','dir','dirsphere'): print('   ',v.ljust(8),' '.join(f'{D[v,k][s][...,1].mean()/r[k]:6.2f}' for k in range(4)))
