# sim.py: the screen probe's expected E/pi at a ceiling point of the #242 test scene, by model.
import numpy as np
X0,X1=2.0,2.1; zc,hz,yc,hy=-1.0,0.4,0.0,0.25; GY=-3; GX0=2.6; GX1=40; GHZ=25; L0=40
def ead(sq):
    p=sq*2-1; a=np.abs(p); sd=1-(a[...,0]+a[...,1]); r=1-np.abs(sd)
    phi=np.where(r==0,1.0,(a[...,1]-a[...,0])/np.where(r==0,1,r)+1)*np.pi/4
    z=np.where(sd>=0,1-r*r,-(1-r*r)); s=r*np.sqrt(np.maximum(2-r*r,0))
    return np.stack([np.sign(p[...,0]+1e-30)*np.cos(phi)*s,np.sign(p[...,1]+1e-30)*np.sin(phi)*s,z],-1)
def radiance(p,d):
    with np.errstate(divide='ignore',invalid='ignore'):
        t=(X0-p[0])/d[...,0]; iy=p[1]+t*d[...,1]; iz=p[2]+t*d[...,2]
        t1=(X1-p[0])/d[...,0]; oy=p[1]+t1*d[...,1]; oz=p[2]+t1*d[...,2]
        ok=(d[...,0]>0)&(abs(iy-yc)<=hy)&(abs(iz-zc)<=hz)&(abs(oy-yc)<=hy)&(abs(oz-zc)<=hz)&(d[...,1]<0)
        s=(GY-p[1])/d[...,1]; gx=p[0]+s*d[...,0]; gz=p[2]+s*d[...,2]
        ok&=(gx>=GX0)&(gx<=GX1)&(abs(gz)<=GHZ)
    return np.where(ok,L0,0.0)
def K(mu): return 0.25+mu/2+5/16*(3*mu**2-1)/2
def run(p,n=np.array([0,-1.,0]),sub=64):
    Om=4*np.pi/64; pt=cm=ex=0
    f=(np.arange(sub)+.5)/sub; U,V=np.meshgrid(f,f)
    rows=[]
    for c in range(64):
        cx,cy=c%8,c//8
        sq=np.stack([(cx+U)/8,(cy+V)/8],-1); d=ead(sq); Lr=radiance(p,d); mu=d@n
        pt+=Om*(Lr*K(mu)).mean(); cm+=Om*Lr.mean()*K(mu).mean(); ex+=Om*(Lr*np.maximum(mu,0)).mean()
        if Lr.mean()>0: rows.append((c,Lr.mean()/L0,(Lr*K(mu)).mean()/max(Lr.mean(),1e-9),K(mu).mean()))
    return ex/np.pi,pt/np.pi,cm/np.pi,rows
for p in [(0,1.5,-1)]:
    ex,pt,cm,rows=run(np.array(p,float))
    print(p,'exact %.4f point %.4f (%.3f) cellmean %.4f (%.3f)'%(ex,pt,pt/ex,cm,cm/ex))
    for r in rows: print('  cell %2d cover %.3f K-at-light %.3f K-cell-mean %.3f'%r)
