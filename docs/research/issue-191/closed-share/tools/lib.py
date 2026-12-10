import numpy as np, os
FP=os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
NC=14024; SIDE=[16,16,18]; FIRST=[0,4096,8192]; LUM=np.array([.2126,.7152,.0722])
def steps():
    o=[]
    for d in range(32):
        k=d//4; v=np.ones(3,int)
        if d%4<3: v[d%4]=3
        o.append(v*(1-2*np.array([k&1,(k>>1)&1,k>>2])))
    return np.array(o)
STEP=steps()
def oct(x):
    a=(x&0xfff)/4095*2-1; b=((x>>12)&0xfff)/4095*2-1
    n=np.stack([a,b,1-abs(a)-abs(b)],-1); t=np.maximum(-n[...,2],0)
    n[...,0]+=np.where(n[...,0]>=0,-t,t); n[...,1]+=np.where(n[...,1]>=0,-t,t)
    return n/np.linalg.norm(n,axis=-1,keepdims=True)
class V:
    def __init__(s,f,D=None):
        s.D=D or FP+'/dump'; s.f=f
        r=np.fromfile(f'{s.D}/volume-{f:03d}.bin',np.uint32); s.r=r
        def u(off,n): return r[off//4:off//4+n]
        s.grids=u(0,12).view(np.float32).reshape(3,4)
        ps=u(64,NC*6*16).view(np.float32).reshape(NC,6,4,4); s.an=ps[:,:,0]; s.place=ps[:,:,1,:3]; s.mov=ps[:,:,2]; s.movn=ps[:,:,3]
        s.sent=u(5385280,NC*6*4).view(np.float32).reshape(NC,6,4)
        s.planes=u(6731584,NC*6*2).reshape(NC,6,2)
        s.last=u(7404736,NC*6*8).view(np.float32).reshape(NC,6,2,4); s.movl=u(10097344,NC*6*8).view(np.float32).reshape(NC,6,2,4)
        s.vis=u(12789952,NC*6).reshape(6,NC).T
        s.taps=u(13126528,NC*27*2).reshape(27,NC,2)
        s.prep=u(16155712,NC*32*4).reshape(-1,4)
        s.field=u(23336000,NC*32*2).view(np.float16).reshape(-1,4).astype(np.float32)
        s.bounce=u(26926144,NC*6*4).view(np.float32).reshape(NC,6,4)
        s.filt=u(28272448,NC*12*4).view(np.float32).reshape(NC,12,4)
        w=u(30965056,NC); st=np.stack([(w>>(10*k))&1023 for k in range(3)],-1).astype(int); st[st>511]-=1024; s.fp=st/1024
        s.centers=u(31021152,NC*3).reshape(NC,3)
        s.looks=u(52393728,NC*84).reshape(NC,6,2,7)
        s.border=u(57105792,32*12*4).view(np.float32).reshape(32,12,4)
        s.mask=s.planes[...,1]>>16; s.normal=oct(s.planes[...,0]); s.off=(s.planes[...,1]&0xffff)/65535*4-2; s.facing=(s.planes[...,0]>>24)&7
        s.dropped=(s.planes[:,0,0]>>27)&1
        s.kept=s.mask!=0
        c=np.fromfile(f'{s.D}/camera-{f:03d}.bin',np.float32).reshape(-1,4); s.cam=c; s.vp=c[5:9]
    def cell(s,L,c): return FIRST[L]+c[0]+SIDE[L]*(c[1]+SIDE[L]*c[2])
    def coord(s,L,g): l=g-FIRST[L]; n=SIDE[L]; return np.array([l%n,l//n%n,l//n//n])
    def F(s,L,d,c): return s.field[32*FIRST[L]+d*SIDE[L]**3+s.cell(L,c)-FIRST[L]]
    def P(s,L,d,c): return s.prep[32*FIRST[L]+d*SIDE[L]**3+s.cell(L,c)-FIRST[L]]
    def project(s,p):  # camera-relative m -> uv
        q=np.concatenate([p,np.ones(p.shape[:-1]+(1,))],-1)@s.vp; return (q[...,:2]/q[...,3:])*.5+.5, q[...,3]
    def tris(s):
        t=np.fromfile(f'{s.D}/tris-{s.f:03d}.bin',np.float32).reshape(-1,12); return t[:,:9].reshape(-1,3,3),t[:,9:]
def tapw(step,i):
    m=abs(step); ax=0 if m[0]>=max(m[1],m[2]) else (1 if m[1]>=m[2] else 2); u,v=(ax+1)%3,(ax+2)%3
    sh=np.array([m[u],m[v]])/m[ax]; c=np.array([i%2,i//2]); w=np.where(c==1,sh,1-sh); o=np.zeros(3,int)
    o[ax]=-np.sign(step[ax]); o[u]=-c[0]*np.sign(step[u]); o[v]=-c[1]*np.sign(step[v]); return w[0]*w[1],o
def tvi(v): return (v[0]+1)+3*(v[1]+1)+9*(v[2]+1)
