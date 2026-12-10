# The light volume's buffer of a dump, as arrays (volume.glsl, LightGrid).
from common import *
LEV=3; SIDE=[16,16,18]; FIRST=[0,4096,8192]; CC=14024; DIR=32
def half4(u): return np.frombuffer(u.astype('<u4').tobytes(),'<f2').astype(np.float32).reshape(u.shape[:-1]+(4,))
class Vol:
    def __init__(s,sc,fr='023'):
        b=np.fromfile(f'{PT}/dump/{sc}/volume-{fr}.bin','<u4'); f=b.view('<f4'); s.b=b; s.grids=f[:12].reshape(3,4)
        g=lambda off,n,view=f:view[off//4:off//4+n]; K=CC*6
        s.surf=g(64,K*16).reshape(K,4,4); s.sent=g(5385280,K*4).reshape(K,4); s.planes=g(6731584,K*2,b).reshape(K,2)
        s.lasting=g(7404736,K*8).reshape(K,2,4); s.movers=g(10097344,K*8).reshape(K,2,4); s.vis=g(12789952,K,b).reshape(6,CC)
        s.taps=g(13126528,CC*27*2,b).reshape(27,CC,2); s.prep=g(16155712,CC*DIR*4,b).reshape(-1,4); s.field=half4(g(23336000,CC*DIR*2,b).reshape(-1,2))
        s.bounce=g(26926144,K*4).reshape(K,4); s.filtered=g(28272448,CC*48).reshape(CC,12,4); s.fp=g(30965056,CC,b)
        s.looks=g(52393728,CC*84,b).reshape(K,2,7); s.border=g(57105792,DIR*48).reshape(DIR,12,4)
        s.pass_=(s.taps[...,0]&0xffff)/65535.
    def fieldAt(s,level,cells): # [cell, direction, 4]
        n=SIDE[level]**3; return np.stack([s.field[DIR*FIRST[level]+d*n+cells] for d in range(DIR)],1)
    def point(s,level,cells): # the field points, meters from the eye
        w=s.fp[FIRST[level]+cells].astype(np.int64); st=np.stack([(w>>k)&1023 for k in (0,10,20)],-1); st=np.where(st>511,st-1024,st); n=SIDE[level]
        c=np.stack([cells%n,cells//n%n,cells//n//n],-1); return (c+.5+st/1024.)*s.grids[level,3]+s.grids[level,:3]
def steps():
    o=[]
    for d in range(32):
        v=np.ones(3); m=d%4
        if m<3: v[m]=3
        q=d//4; o.append(v*(1-2*np.array([q&1,q>>1&1,q>>2])))
    return np.array(o)
SRC=-steps()/np.linalg.norm(steps(),axis=1)[:,None]
DIAG=0.3271; W_=np.where(np.arange(32)%4==3,DIAG,(np.pi/2-DIAG)/3)
