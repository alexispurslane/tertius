# The last stage: the diffuse light that the floor's pixels read (the indirect cache; below 5 m it is the volume alone) against the up lobes
# of the cells at the same place and the traced light.
from vol import *
for sc in ('orbitcabin','w30','cabin'):
    env={'SUNFAR':'1'} if sc=='orbitcabin' else {}
    v=Vol(sc); d=Dump(sc); u=np.fromfile(f'{d.D}/cache-023.bin','<u4').reshape(H,W,4); f21=lambda q:(q<<np.uint32(10)).view('<f4').astype(float); x,y=u[...,0],u[...,1]; ind=(np.stack([f21(x&0x1fffff),f21((x>>21)|((y&0x3ff)<<11)),f21((y>>10)&0x1fffff)],-1)/np.maximum(d.base,1e-4))@LUM; K,g,N,lo,hi,x0,x1=SC[sc]; yy,xx=np.mgrid[0:H,0:W]; ch=np.abs(d.p).max(-1)
    fl=(d.n[...,1]>.95)&(np.abs(xx-x0*W)<40)&(-d.p[...,1]>lo)&(-d.p[...,1]<hi); L=2
    for b in (2.5,3,3.5,4,4.5,5,6,7,8):
        m=fl&(np.abs(ch-b)<.12)
        if m.sum()<10: continue
        q=(d.p[m]-v.grids[L,:3]); q[:,1]+=.45; c=np.floor(q).astype(int); k=FIRST[L]+c[:,0]+18*(c[:,1]+18*c[:,2]); lobe=v.filtered[k,2,:3]@LUM; w=np.argwhere(m)[::max(1,m.sum()//12)]
        pt=trace(sc,'irr',points(d,w[:,0],w[:,1]),'d8',60000,**env).reshape(-1,16).mean(0); e=ind[m].mean()
        print(f'{sc:10} {b:3} m pixel {e:.5f} | lobes {lobe.mean():.5f} | pixel / lobes {e/lobe.mean():.2f} | traced 2 surfaces {pt[3]:.5f} all {pt[0]:.5f} | pixel / traced: 2 surf {e/pt[3]:.2f} all {e/pt[0]:.2f}')
