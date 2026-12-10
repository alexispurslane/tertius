# Design C on the CPU: the engine's sweeps with the weights of a dump (volume.sweepPrep) and a given light at the outer grid's border.
from farread import *
class Volc:
    def __init__(s,dir):
        b=np.fromfile(f'{dir}/volume-023.bin','<u4'); f=b.view('<f4'); s.G=f[:12].reshape(3,4).astype(float); s.b=b
        p=b[16155712//4:16155712//4+CC*DIR*4].reshape(-1,4); s.w=np.stack([p[:,2]&65535,p[:,2]>>16,p[:,3]&65535,p[:,3]>>16],-1)/65535.; s.wp=((p[:,1]>>16)&0x7fff)/32767.
        s.field=half4(b[23336000//4:23336000//4+CC*DIR*2].reshape(-1,2)); s.fp=b[30965056//4:30965056//4+CC].astype(np.int64)
        s.filt=f[28272448//4:28272448//4+CC*48].reshape(CC,12,4)[...,:3]@LUM; s.farl=half4(b[87475712//4:87475712//4+CC*24].reshape(CC,12,2))[...,:3]@LUM
    def points(s,L):
        n=SIDE[L]; i=np.arange(n**3); w=s.fp[FIRST[L]:FIRST[L]+n**3]; st=np.stack([(w>>k)&1023 for k in (0,10,20)],-1); st=np.where(st>511,st-1024,st); return np.stack([i%n,i//n%n,i//n//n],-1)+.5+st/1024.
    def sweep(s,border):
        # border(d, o): the light at the outside cells o (integer, in the outer grid's cells) along direction d, shape (m, k). Returns [level] -> (32, cells, k).
        out=[None]*3; ST=steps().astype(int)
        for L in (2,1,0):
            n=SIDE[L]; F=None; i=np.arange(n**3); C=np.stack([i%n,i//n%n,i//n//n],-1)
            if L<2: r=s.G[L,3]/s.G[L+1,3]; N2=SIDE[L+1]; q=np.clip(np.floor((s.G[L,:3]-s.G[L+1,:3])/s.G[L+1,3]+(1e-4)+0*r).astype(int),-99,99)
            def parent(d,c):
                if L==2: return border(d,c)
                co=np.clip(np.floor((s.G[L,:3]-s.G[L+1,:3])/s.G[L+1,3]+(c+.5)*s.G[L,3]/s.G[L+1,3]+1e-5).astype(int),0,SIDE[L+1]-1); return out[L+1][d][co[:,0]+SIDE[L+1]*(co[:,1]+SIDE[L+1]*co[:,2])]
            for d in range(32):
                st=ST[d]; a=int(np.argmax(abs(st))); u,v=(a+1)%3,(a+2)%3; off=[]
                for t in range(4): o=np.zeros(3,int); o[a]=-np.sign(st[a]); o[u]=-(t%2)*np.sign(st[u]); o[v]=-(t//2)*np.sign(st[v]); off.append(o)
                W=s.w[DIR*FIRST[L]+d*n**3:][:n**3]; Wp=s.wp[DIR*FIRST[L]+d*n**3:][:n**3]; res=None
                for sl in range(n):
                    k=sl if st[a]>0 else n-1-sl; m=np.nonzero(C[:,a]==k)[0]; acc=0
                    for t in range(4):
                        cc=C[m]+off[t]; ins=((cc>=0)&(cc<n)).all(1); g=W[m,t]>0; val=None
                        if (g&~ins).any(): e=parent(d,cc[g&~ins]); val=np.zeros((len(m),e.shape[1])); val[g&~ins]=e
                        if (g&ins).any():
                            if val is None: val=np.zeros((len(m),res.shape[1]))
                            x=cc[g&ins]; val[g&ins]=res[x[:,0]+n*(x[:,1]+n*x[:,2])]
                        if val is not None: acc=acc+W[m,t][:,None]*val
                    g=Wp[m]>0
                    if g.any(): e=parent(d,C[m][g]); val=np.zeros((len(m),e.shape[1])); val[g]=e; acc=acc+Wp[m][:,None]*val
                    if res is None: kk=acc.shape[1] if not np.isscalar(acc) else s.k; res=np.zeros((n**3,kk))
                    if not np.isscalar(acc): res[m]=acc
                if F is None: F=np.zeros((32,)+res.shape)
                F[d]=res
            out[L]=F
        return out
