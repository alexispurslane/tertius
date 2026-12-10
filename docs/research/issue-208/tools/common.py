# The readouts and the dump of one scene, at the render size of the dump (1280 x 720).
import sys,os,numpy as np,subprocess
sys.path.insert(0,os.path.join(os.path.dirname(os.path.abspath(__file__)),'..','tools')); sys.path.insert(0,os.path.dirname(os.path.abspath(__file__)))
from readout import decode
S=os.environ['S']; PT=f'{S}/pt8'; LUM=np.array([.2126,.7152,.0722]); W,H=1280,720
SC={'w30':(f'{S}/takes/w30',0,(0,1,0),1.2,2.7,.45,.45),'cabin':(f'{S}/takes/g',0,(0,1,0),1.3,2.6,.42,.42),'orbitcabin':(f'{S}/takes/g',6,(0,1,0),1.4,1.9,.4,.4)}
def srgb(v): return np.where(v<=.04045,v/12.92,((v+.055)/1.055)**2.4)
def octd(a):
    x,y=a[...,0],a[...,1]; n=np.stack([x,y,1-abs(x)-abs(y)],-1); t=np.maximum(-n[...,2],0)
    n[...,0]+=np.where(n[...,0]>=0,-t,t); n[...,1]+=np.where(n[...,1]>=0,-t,t); return n/np.linalg.norm(n,axis=-1,keepdims=True)
class Dump:
    def __init__(s,sc):
        D=f'{PT}/dump/{sc}'; s.D=D; rd=lambda n,c:np.fromfile(f'{D}/{n}-023.bin',np.float32).reshape(H,W,c)
        s.dd=rd('dd',4)[...,:3]; s.base=srgb(rd('base',4)/255)[...,:3]; s.dist=rd('dist',1)[...,0]; s.n=octd(rd('normal',4)[...,:2].copy()); s.hdr=rd('hdr',4)[...,:3]
        cam=np.fromfile(f'{D}/camera-023.bin',np.float32).reshape(-1,4); X,Y=np.meshgrid(np.arange(W)+.5,np.arange(H)+.5)
        M=np.linalg.inv(cam[5:9].astype(float)); q=np.stack([X/W*2-1,Y/H*2-1,np.full_like(X,.5),np.ones_like(X)],-1)@M; d=q[...,:3]/q[...,3:]; d/=np.linalg.norm(d,axis=-1,keepdims=True)
        s.ray=np.where(((d@cam[2,:3])<0)[...,None],-d,d); s.p=s.ray*s.dist[...,None]
def trace(sc,mode,pts,tag,ns,**env):
    a,b=f'{PT}/in-{sc}-{tag}.bin',f'{PT}/out-{sc}-{tag}.bin'; np.asarray(pts,np.float64).tofile(a)
    subprocess.run([f'{PT}/pt',f'{PT}/dump/{sc}','023',mode,a,b,str(ns)],check=True,env={**os.environ,**env}); return np.fromfile(b)
def points(d,ys,xs):
    t=d.dist[ys,xs]; r=d.ray[ys,xs]*(t>0)[...,None]; return np.concatenate([d.ray[ys,xs]*np.maximum(t-.05,0)[...,None],r],-1).reshape(-1,6)
A_IN=np.array([[0.59719,0.35458,0.04823],[0.07600,0.90834,0.01566],[0.02840,0.13383,0.83777]]); A_OUT=np.array([[1.60475,-0.53108,-0.07367],[-0.10208,1.10813,-0.00605],[-0.00327,-0.07276,1.07602]])
def tone(rgb,scale):
    v=np.maximum(rgb*scale,0)@A_IN.T; y=(v*v+.0245786*v-.000090537)/(.983729*v*v+.4329510*v+.238081); y=np.clip(y@A_OUT.T,0,1)
    return (255*np.where(y<=.0031308,12.92*y,1.055*y**(1/2.4)-.055)+.5).astype(np.uint8)
EXP={'w30':4.0428934,'cabin':-0.004119873,'orbitcabin':4.101573}
