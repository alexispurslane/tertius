"""RESEARCH tool code of #90, never for merge: reads a dump's G-buffer targets (848 x 477: distance, octahedral normals,
HDR), fits the camera's yaw and pitch to the corridor walls' planes (vertical field of view 60 degrees) and maps pixels
to camera-relative places and back."""
import numpy as np
W,H=848,477
def load(prefix):
    dist=np.fromfile(prefix+'-distance.bin',np.float32).reshape(H,W)
    nr=np.fromfile(prefix+'-normals.bin',np.float32).reshape(H,W,4)
    hdr=np.fromfile(prefix+'-hdr.bin',np.float32).reshape(H,W,4)
    return dist,nr,hdr
def octa(e):
    x,y=e[...,0],e[...,1]
    z=1-np.abs(x)-np.abs(y)
    t=np.clip(-z,0,None)
    x=x+np.where(x>=0,-t,t); y=y+np.where(y>=0,-t,t)
    n=np.stack([x,y,z],-1); return n/np.linalg.norm(n,axis=-1,keepdims=True)
def rays(fov=np.pi/3):
    th=np.tan(fov/2); a=W/H
    u=((np.arange(W)+0.5)/W*2-1)*th*a
    v=(1-(np.arange(H)+0.5)/H*2)*th
    U,V=np.meshgrid(u,v)
    d=np.stack([U,V,-np.ones_like(U)],-1)
    return d/np.linalg.norm(d,axis=-1,keepdims=True)
def rot(yaw,pitch,roll=0.0):
    cp,sp=np.cos(pitch),np.sin(pitch); cy,sy=np.cos(yaw),np.sin(yaw); cr,sr=np.cos(roll),np.sin(roll)
    Rx=np.array([[1,0,0],[0,cp,-sp],[0,sp,cp]]); Ry=np.array([[cy,0,sy],[0,1,0],[-sy,0,cy]]); Rz=np.array([[cr,-sr,0],[sr,cr,0],[0,0,1]])
    return Ry@Rx@Rz
def fit(dist,n):
    d=rays(); best=None
    flat=n.reshape(-1,3); D=d.reshape(-1,3); r=dist.reshape(-1)
    groups=[]
    for target in [(0,1,0),(-0.941,-0.27,0.202),(0.941,-0.27,0.202)]:
        m=(np.abs(flat-np.array(target)).max(1)<0.02)&(r>0.3)&(r<12)
        groups.append((np.array(target),np.where(m)[0][::7]))
    for yaw in np.radians(np.arange(-20,20.1,0.5)):
        for pitch in np.radians(np.arange(-40,10.1,0.5)):
            R=rot(yaw,pitch); cost=0
            for t,idx in groups:
                p=(D[idx]@R.T)*r[idx,None]; s=p@t; cost+=s.var()
            if best is None or cost<best[0]: best=(cost,yaw,pitch)
    return best
def world(dist,yaw,pitch,roll=0.0):
    return (rays()@rot(yaw,pitch,roll).T)*dist[...,None]
def fitfine(dist,n,yaw0,pitch0,span=1.0,step=0.05):
    d0=rays(); best=None; flat=n.reshape(-1,3); r=dist.reshape(-1); D0=d0.reshape(-1,3)
    groups=[]
    for t in [(-0.941,-0.27,0.202),(0.941,-0.27,0.202)]:
        t=np.array(t); m=np.where((np.abs(flat-t).max(1)<0.02)&(r>0.3)&(r<12))[0][::5]; groups.append((t,m))
    for dy in np.radians(np.arange(-span,span+1e-9,step)):
        for dp in np.radians(np.arange(-span,span+1e-9,step)):
            R=rot(yaw0+dy,pitch0+dp); cost=sum(((D0[m]@R.T*r[m,None])@t).var() for t,m in groups)
            if best is None or cost<best[0]: best=(cost,yaw0+dy,pitch0+dp)
    return best
def project(pos_cam, yaw, pitch, fov=np.pi/3):
    """camera-relative world points -> pixel (x, y) and distance"""
    c=pos_cam@rot(yaw,pitch)   # into camera axes (R^T p)
    th=np.tan(fov/2); a=W/H
    u=c[:,0]/(-c[:,2])/(th*a); v=c[:,1]/(-c[:,2])/th
    return (u+1)/2*W-0.5, (1-v)/2*H-0.5, np.linalg.norm(pos_cam,axis=1)
