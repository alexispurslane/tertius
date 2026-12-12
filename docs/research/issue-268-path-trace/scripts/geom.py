# geom.py: the doorway walk's analytic camera (GlossyFloorRenderTests): eye at EyeAt(frame), pitched 15 deg down,
# vertical field of view 60 deg, 640 x 360, pixel centres, no jitter. Points are world positions in m.
import numpy as np
W,H=640,360
FOV=np.pi/3
PITCH=15*np.pi/180
STEP=1.4/60
def eye(frame): return np.array([0.0,0.0,-STEP*frame])
def project(p,frame):
    q=np.asarray(p,float)-eye(frame)
    c,s=np.cos(PITCH),np.sin(PITCH)
    y=q[...,1]*c-q[...,2]*s; z=q[...,1]*s+q[...,2]*c; x=q[...,0]
    ty=np.tan(FOV/2); tx=ty*W/H; d=-z
    return np.stack([(x/d/tx*0.5+0.5)*W,(0.5-y/d/ty*0.5)*H],-1)
def rays(frame):
    ys,xs=np.mgrid[0:H,0:W]+0.5
    ty=np.tan(FOV/2); tx=ty*W/H
    nx=xs/W*2-1; ny=1-ys/H*2
    d=np.stack([nx*tx,ny*ty,-np.ones_like(nx)],-1)
    c,s=np.cos(PITCH),np.sin(PITCH)
    # camera to world: rotate by -PITCH about x
    y=d[...,1]*c+d[...,2]*s; z=-d[...,1]*s+d[...,2]*c
    d=np.stack([d[...,0],y,z],-1); return d/np.linalg.norm(d,axis=-1,keepdims=True)
FLOOR=-1.5
DOOR=dict(lo=np.array([-1.2,-1.5,-8.2]),hi=np.array([1.2,1.0,-8.0]))
LAMPS=[dict(lo=np.array([x-0.075,-1.5,-8.075]),hi=np.array([x+0.075,-1.35,-7.925])) for x in (-2.5,2.2)]
def box_t(o,d,b):
    with np.errstate(divide='ignore',invalid='ignore'):
        t0=(b['lo']-o)/d; t1=(b['hi']-o)/d
    tn=np.nanmax(np.minimum(t0,t1),-1); tf=np.nanmin(np.maximum(t0,t1),-1)
    return np.where((tn<=tf)&(tf>0),tn,np.inf)
def floor_mask(frame):
    o=eye(frame); d=rays(frame)
    tf=np.where(d[...,1]<0,(FLOOR-o[1])/d[...,1],np.inf)
    tb=np.minimum.reduce([box_t(o,d,b) for b in [DOOR]+LAMPS])
    return np.isfinite(tf)&(tf<tb)
if __name__=='__main__':
    f=100
    print('eye',eye(f))
    print('door foot (front, x=0)',project([0,-1.5,-8.0],f))
    print('reflection bottom edge (mirror of door top, x=0)',project([0,-4.0,-8.0],f))
    for y in (-1.5,-2.0,-2.75,-3.5,-4.0): print('left edge mirror y',y,project([-1.2,y,-8.0],f))
    for x in (-2.5,2.2): print('lamp',x,'foot',project([x,-1.5,-7.925],f),'mirror centre',project([x,-1.575,-7.925],f),'mirror bottom',project([x,-1.65,-7.925],f))
    m=floor_mask(f); print('floor pixels',m.sum())
