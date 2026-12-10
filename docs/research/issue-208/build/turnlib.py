SCENE=__import__("os").environ.get("SCENE","w30")
# turn.py <scene> [k ...]: turned lines on the CPU, design by design. Each of the 32 cones is cut into k x k parts. A part's sweep
# runs along the part's own mean direction: the four taps of the cone keep their transfers g (the dump's weight over its
# geometric share), and take the turned direction's geometric shares. The border gives each part the exact light of the
# part's directions, read from the place on the box's face outward (the tracer's first surface with its direct light).
#   time:  every cone shows one part per turn of 6 draws, the parts in turn. "ease" shows the newest part's estimate,
#          eased over one turn. "window" shows the mean of the last P parts' estimates, so a settled cell holds still.
#   space: neighboring cells take different parts in the same draw (by their coordinates across the cone's axis), and a
#          filter over 2 x 2 x 2 (tent) or 3 x 3 x 3 (box) cells averages them.
# Up lobes are E / pi of the light straight from outside, as pool3.py. Results print as tables; arrays go to turn-<scene>.npz.
from bline import *
import json
np.set_printoptions(suppress=True,linewidth=220,precision=4)
sc=SCENE; KS=[1]; e_=SUN.get(sc,{})
v=Volc(f'{PT}/dumpc/i2.0/{sc}'); lo=v.G[2,:3]; ST_=steps().astype(int)
D,Q,I=cones(v); X=exact(sc,D,Q)[...,0]          # [places, 64 directions of the cone] the exact light
def frame(a): t=np.cross(a,[0,1,0]); t/=np.linalg.norm(t); return t,np.cross(a,t)
FR=[frame(a) for a in SRC]
def parts(k):
    # part of each of the 64 directions of each cone, the nonempty parts, their travel directions and up weights
    PA=np.zeros((32,64),int); out=[]
    for d in range(32):
        q=CONE[d]; a=q@FR[d][0]; b=q@FR[d][1]; p=np.clip(((a/.36+1)/2*k).astype(int),0,k-1)*k+np.clip(((b/.36+1)/2*k).astype(int),0,k-1)
        ne=sorted(set(p.tolist())); m={x:i for i,x in enumerate(ne)}; PA[d]=[m[x] for x in p]
        up=np.maximum(q[:,1],0); tot=up.sum(); L=[]
        for i in range(len(ne)):
            s=PA[d]==i; mid=q[s].mean(0); mid/=np.linalg.norm(mid); L.append(dict(travel=-mid,share=s.mean(),up=CW[d,2]*(up[s].sum()/tot if tot>0 else s.mean())))
        out.append(L)
    return PA,out
def offs(d,travel=None):
    st=ST_[d]; a=int(np.argmax(abs(st))); u,w_=(a+1)%3,(a+2)%3; s=np.sign(st); t=st if travel is None else travel
    fu=np.clip(t[u]*s[u]/(t[a]*s[a]),0,1); fv=np.clip(t[w_]*s[w_]/(t[a]*s[a]),0,1)
    geo=np.array([(1-fu)*(1-fv),fu*(1-fv),(1-fu)*fv,fu*fv]); O=[]
    for t_ in range(4): o=np.zeros(3,int); o[a]=-s[a]; o[u]=-(t_%2)*s[u]; o[w_]=-(t_//2)*s[w_]; O.append(tuple(o))
    return O,geo,a,u,w_
# the transfers g of each tap: the dump's weight over the direction's geometric share, or the mean over the directions that share the tap
Gt={}
for L in (2,1,0):
    n=SIDE[L]; acc={}
    for d in range(32):
        O,geo,*_=offs(d); W=v.w[DIR*FIRST[L]+d*n**3:][:n**3]
        for t in range(4):
            if geo[t]>0: acc.setdefault(O[t],[]).append(W[:,t]/geo[t])
    mean={o:np.mean(l,0) for o,l in acc.items()}
    for d in range(32):
        O,geo,*_=offs(d); W=v.w[DIR*FIRST[L]+d*n**3:][:n**3]
        Gt[L,d]=np.stack([W[:,t]/geo[t] if geo[t]>0 else mean[O[t]] for t in range(4)],1)
def sweepW(border,wsel):
    out=[None]*3
    for L in (2,1,0):
        n=SIDE[L]; F=np.zeros((32,n**3)); i=np.arange(n**3); C=np.stack([i%n,i//n%n,i//n//n],-1)
        def parent(d,c):
            if L==2: return border(d,c)
            co=np.clip(np.floor((v.G[L,:3]-v.G[L+1,:3])/v.G[L+1,3]+(c+.5)*v.G[L,3]/v.G[L+1,3]+1e-5).astype(int),0,SIDE[L+1]-1); return out[L+1][d][co[:,0]+SIDE[L+1]*(co[:,1]+SIDE[L+1]*co[:,2])]
        for d in range(32):
            st=ST_[d]; a=int(np.argmax(abs(st))); O,_,*_=offs(d); W,Wp=wsel(L,d,C); res=np.zeros(n**3)
            for sl in range(n):
                k_=sl if st[a]>0 else n-1-sl; m=np.nonzero(C[:,a]==k_)[0]; acc=np.zeros(len(m))
                for t in range(4):
                    cc=C[m]+np.array(O[t]); ins=((cc>=0)&(cc<n)).all(1); g=W[m,t]>0
                    if (g&~ins).any(): acc[g&~ins]+=W[m,t][g&~ins]*parent(d,cc[g&~ins])
                    if (g&ins).any(): x=cc[g&ins]; acc[g&ins]+=W[m,t][g&ins]*res[x[:,0]+n*(x[:,1]+n*x[:,2])]
                g=Wp[m]>0
                if g.any(): acc[g]+=Wp[m][g]*parent(d,C[m][g])
                res[m]=acc
            F[d]=res
        out[L]=F
    return out
ID=lambda o:(o[:,0]+1)+20*((o[:,1]+1)+20*(o[:,2]+1))
def borders(PA,P):
    B={}
    for d in range(32):
        s=D==d
        for p in range(len(P[d])): b=np.zeros(8000); b[I[s]]=X[s][:,PA[d]==p].mean(1); B[d,p]=b
    return B
def Wdump(L,d,C): n=SIDE[L]; return v.w[DIR*FIRST[L]+d*n**3:][:n**3],v.wp[DIR*FIRST[L]+d*n**3:][:n**3]
def Wturn(P,pick):
    # pick(L,d,C) -> the part of each cell
    def f(L,d,C):
        n=SIDE[L]; _,Wp=Wdump(L,d,C); pa=pick(L,d,C); geo=np.stack([offs(d,P[d][p]['travel'])[1] for p in range(len(P[d]))])
        return Gt[L,d]*geo[pa],Wp
    return f
