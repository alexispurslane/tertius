# Two choices of the build against the tracer: what a line takes that starts behind a surface, and the light that the eye's shape is taken over:
# M, the cone's mean at the eye, or O, what the sweeps bring to the eye in the open (no planes).
from bline import *
import copy
np.set_printoptions(suppress=True,linewidth=220,precision=3); rng=np.random.default_rng(4)
def read3(S_,N,D,Q,st0,tag='r'):
    S_.astype(float).tofile(f'{PT}/cs-{tag}.bin'); np.concatenate([Q,D[:,None]],1).astype(float).tofile(f'{PT}/ci-{tag}.bin'); subprocess.run([f'{PT}/cread3',f'{PT}/cs-{tag}.bin',str(N),f'{PT}/ci-{tag}.bin',f'{PT}/co-{tag}.bin',str(M),'2','999','1e9','0','0','5',f'{PT}/cones.bin'],check=True,env={**os.environ,'ST0':str(st0)}); return np.fromfile(f'{PT}/co-{tag}.bin').reshape(len(D),M)
def opened(v):
    o=copy.copy(v); o.w=np.zeros_like(v.w); o.wp=np.zeros_like(v.wp); n=18**3
    for d in range(32):
        st=abs(ST[d]); a=int(np.argmax(st)); fu,fv=st[(a+1)%3]/st[a],st[(a+2)%3]/st[a]; o.w[DIR*FIRST[2]+d*n:][:n]=[(1-fu)*(1-fv),fu*(1-fv),(1-fu)*fv,fu*fv]
    return o
def sweep2(v,B): # the outer grid alone
    import sweepc; return sweepB(v,B)[2]
def atEye(v,F): # the eight cells around the eye
    q=-v.G[2,:3]-.5; b=np.floor(q).astype(int); f=q-b; r=0
    for k in range(8): o=np.array([k&1,k>>1&1,k>>2]); c=b+o; r=r+np.prod(np.where(o,f,1-f))*F[:,c[0]+18*(c[1]+18*c[2])]
    return r
for sc in ('deck','handoff540','cabin','w30','hall30','orbitcabin'):
    dr=f'{PT}/dumpc/i2.0/{sc}'; v=Volc(dr); L_,inv,N=store(dr); S_=np.stack([L_,inv],-1); K,F,U=eyeShape(L_,N); w,om=rays(N); Dn=np.argmax(w@SRC.T,1); Mn=np.bincount(Dn,L_*om,32)/np.bincount(Dn,om,32)
    D,Q,I=cones(v); p=v.points(2)+v.G[2,:3]; T=v.field[DIR*FIRST[2]:,3].reshape(32,-1); t=None
    if sc in ('deck','handoff540','cabin','w30'):
        ok=T.mean(0)>.1; near=np.nonzero((abs(p)<4).all(1)&ok)[0]; far=np.nonzero((abs(p).max(1)>4)&(abs(p)<8).all(1)&ok)[0]; c=np.concatenate([rng.choice(near,min(200,len(near)),False),rng.choice(far,min(300,len(far)),False)]); nn=min(200,len(near))
        f=f'{PT}/c13-{sc}.npy'
        if not os.path.exists(f): np.save(f,trace(sc,'lobes',p[c],'c13',100000).reshape(-1,6,13)[:,:,6:8].sum(2))
        t=np.load(f); now=np.einsum('dc,ds->cs',T,F)[c]; e=lambda a,s:round(abs(a[s]-t[s]).sum()/t[s].sum(),3); m=lambda a,s:a[s].sum(0)/np.maximum(t[s].sum(0),1e-9); A,B_=slice(0,nn),slice(nn,None)
        print(f'{sc}: base masked aside, today formula T F: near error {e(now,A)} far {e(now,B_)}')
    for st0 in (0,1):
        B=toB(D,I,read3(S_,N,D,Q,st0).mean(1)); G=sweep2(v,B); O=atEye(v,sweep2(opened(v),B)[...,0])
        for n,X in (('M',Mn),('O',O),('max(M,O)',np.maximum(Mn,O))):
            Kx=np.where(X[:,None]>1e-9,F/np.maximum(X,1e-9)[:,None],U); l=lobes(G,Kx)
            if t is not None: print(f'   start hidden {"dark" if st0 else "surface"}; shape over {n:9s} near error {e(l[c],A)} mean {m(l[c],A)} | far error {e(l[c],B_)} mean {m(l[c],B_)}')
            else:
                if sc=='hall30': k_=(abs(p[:,1])<1.98)&(abs(p[:,[0,2]])<14.98).all(1)
                else: k_=inside(sc,p)
                print(f'{sc} start {st0} over {n:9s} mean {l[k_].mean():.5f} most {l[k_].max():.4f}')
        if st0==0: r=O/np.maximum(Mn,1e-9); print('   O over M by direction',np.sort(r)[[0,4,8,16,24,28,31]], 'weighted by light',(O*W_).sum()/(Mn*W_).sum())
