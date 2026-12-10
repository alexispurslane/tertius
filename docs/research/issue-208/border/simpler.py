# Simplifications of the build: places on the six faces only (an outside cell past an edge takes the place of one face), fewer lines, fewer bisections, a smaller most-steps.
from bline import *
import bline
np.set_printoptions(suppress=True,linewidth=220,precision=3)
T1=dict(w30=np.array([.2099,.3659,.3526,.4368,.5654]),cabin=np.array([1.6613,1.1917,.48,.2462,.0854,.1068])); ROW=dict(w30=[2078,1754,1430,1106,782],cabin=[3698,4022,4346,4670,4994,5318])
def faceOf(o,d): # the face that serves the outside cells o along d: the first outside axis in the order major axis, then x, y, z
    st=ST[d]; a=int(np.argmax(abs(st))); order=[a]+[k for k in range(3) if k!=a]; f=np.full(len(o),-1)
    for k in order: q=((o[:,k]<0)&(st[k]>0))|((o[:,k]>17)&(st[k]<0)); f=np.where((f<0)&q,k,f)
    return f
def facePlaces(v):
    P=v.points(2); out=[]
    for a in range(3):
        for s in (0,1):
            u,w=(a+1)%3,(a+2)%3; j,i=np.mgrid[0:18,0:18]; c=np.zeros((324,3),int); c[:,a]=17*s; c[:,u]=i.ravel(); c[:,w]=j.ravel(); p=P[c[:,0]+18*(c[:,1]+18*c[:,2])].copy(); p[:,a]=18*s; out.append(p+v.G[2,:3])
    return np.stack(out) # [2a+s][i+18j]
def runF(v,S_,N,lines=64,**k):
    FP=facePlaces(v); Dd=[];Qq=[];Ix=[]
    for d in range(32):
        for a in range(3): f=2*a+(0 if ST[d][a]>0 else 1); Dd.append(np.full(324,d)); Qq.append(FP[f]); Ix.append(f*324+np.arange(324))
    Dd,Qq,Ix=map(np.concatenate,(Dd,Qq,Ix)); r=read(S_,N,Dd,Qq,**k)[:,:lines].mean(1); V=np.zeros((32,1944)); V[Dd,Ix]=r
    def b(d,o): a=faceOf(o,d); f=2*a+(ST[d][a]<0); c=np.clip(o,0,17); u,w=(a+1)%3,(a+2)%3; n=np.arange(len(o)); return V[d][f*324+c[n,u]+18*c[n,w]][:,None]
    v.k=1; return v.sweep(b)
VAR=(('outside cells, 64 lines, 5 bisections',None),('six faces, 64 lines, 5 bisections',dict(bis=5)),('six faces, 64 lines, 1 bisection',dict(bis=1)),('six faces, 32 lines, 1 bisection',dict(bis=1,lines=32)),('six faces, 16 lines, 1 bisection',dict(bis=1,lines=16)),('six faces, 32 lines, no bisection',dict(bis=0,lines=32)),('six faces, 32 lines, most 32 steps',dict(bis=1,lines=32,most=32)))
for sc in ('hall30','hall40','orbitcabin','w30','cabin','deck','handoff540'):
    dr=f'{PT}/dumpc/i2.0/{sc}'; v=Volc(dr); L_,inv,N=store(dr); S_=np.stack([L_,inv],-1); K,F,U=eyeShape(L_,N); ref=None; p0=v.points(2)+v.G[2,:3]
    for n,k in VAR:
        base=dict(per=2,most=64,reach=1e9)
        if k is None: D,Q,I=cones(v); G=sweepB(v,toB(D,I,read(S_,N,D,Q,**base).mean(1)))
        else: kk={**base,**k}; G=runF(v,S_,N,**kk)
        l=lobes(G[2],K)
        if sc.startswith('hall'): h=15 if '30' in sc else 20; k_=(abs(p0[:,1])<1.98)&(abs(p0[:,[0,2]])<h-.02).all(1); s=f'mean {l[k_].mean():.5f} most {l[k_].max():.4f}'
        elif sc=='orbitcabin': k_=inside(sc,p0); s=f'mean {l[k_].mean():.5f} most {l[k_].max():.4f}'
        elif sc in ROW: s='up over traced '+str(l[ROW[sc]][:,2]/T1[sc])
        else: s=''
        if ref is None: ref=l
        s+=f' | change against the first: {abs(l-ref).sum()/max(ref.sum(),1e-9):.3f}'; print(f'{sc:12s} {n:40s} {s}')
