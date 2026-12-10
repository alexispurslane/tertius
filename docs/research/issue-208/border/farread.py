# The far read on the CPU: a store of N texels a side (traced, one ray at each texel's center), walked by thin lines from places in the box.
from vol import *
BAS=[((1,0,0),(0,0,-1),(0,1,0)),((-1,0,0),(0,0,1),(0,1,0)),((0,1,0),(1,0,0),(0,0,-1)),((0,-1,0),(1,0,0),(0,0,1)),((0,0,1),(1,0,0),(0,1,0)),((0,0,-1),(-1,0,0),(0,1,0))]
F_,R_,U_=[np.array([b[i] for b in BAS],float) for i in range(3)]
def rays(N,jit=None):
    s=(np.arange(N)+.5)/N; X,Y=np.meshgrid(s,s); X=np.repeat(X[None],6,0); Y=np.repeat(Y[None],6,0)
    if jit is not None: X=X+(jit[0]-.5)/N; Y=Y+(jit[1]-.5)/N
    d=F_[:,None,None]+(2*X[...,None]-1)*R_[:,None,None]+(1-2*Y[...,None])*U_[:,None,None]; l=np.linalg.norm(d,axis=-1,keepdims=True); return (d/l).reshape(-1,3),(4/N/N/l[...,0]**3).reshape(-1)
def texel(d,N):
    a=abs(d); f=np.where((a[:,0]>=a[:,1])&(a[:,0]>=a[:,2]),(d[:,0]<0)*1,np.where(a[:,1]>=a[:,2],2+(d[:,1]<0),4+(d[:,2]<0))); m=a.max(1); x=((d*R_[f]).sum(1)/m*.5+.5)*N; y=(.5-(d*U_[f]).sum(1)/m*.5)*N
    return f*N*N+np.clip(y,0,N-1).astype(int)*N+np.clip(x,0,N-1).astype(int)
def exitT(o,d,lo,side):
    with np.errstate(divide='ignore'): return np.where(d>0,(lo+side-o)/d,(lo-o)/d).min(1)
class Store:
    def __init__(s,sc,N=128,inset=1.,**env):
        v=Vol(sc); s.lo=v.grids[2,:3].astype(float)+inset; s.side=18-2*inset; s.N=N; d,_=rays(N); e=exitT(np.zeros(3),d,s.lo,s.side); o=trace(sc,'rad',np.concatenate([d*e[:,None],d],1),'store',4,**env).reshape(-1,5); s.L=o[:,0]; s.inv=np.where(o[:,1]>0,1/np.maximum(np.linalg.norm(o[:,2:],axis=1),1e-9),0.)
    def walk(s,p,w,steps=12,refine=4,hidden='light',rng=None,texelSteps=None):
        # the line p + t w beyond the box: the eye's direction is k p + w with k = 1 / t, and the line's inverse distance k / |k p + w|
        t0=exitT(p,w,s.lo,s.side); k0=1/np.maximum(t0,1e-3); n=len(w); hit=np.zeros(n,bool); ka=k0.copy(); kb=k0.copy(); out=np.zeros(n); P_=p[None]
        def at(k): x=k[:,None]*P_+w; l=np.linalg.norm(x,axis=1); i=texel(x/l[:,None],s.N); return i,k/l
        i,line=at(k0); behind=s.inv[i]>line*1.01; first=behind.copy(); hit|=behind; prev=k0.copy(); idx=i.copy()
        for j in range(1,steps+1):
            k=k0*(1-j/steps); i,line=at(k); b=(s.inv[i]>line*1.01)&~hit; ka[b]=prev[b]; kb[b]=k[b]; idx[b]=i[b]; hit|=b; prev=np.where(hit,prev,k)
        a,b=ka,kb; m=hit&~first
        for _ in range(refine):
            k=.5*(a+b); i,line=at(k); q=s.inv[i]>line*1.01; b=np.where(q&m,k,b); a=np.where(~q&m,k,a); idx=np.where(q&m,i,idx)
        _,line=at(b); out=np.where(hit,s.L[idx],s.L[texel(w,s.N)]); jump=hit&(s.inv[idx]>1.3*line)
        return np.where(jump,0,out) if hidden=='black' else out
CELLS=dict(orbitcabin=[2078,1754,1430,1105,781],w30=[2078,1754,1430,1106,782],cabin=[3698,4022,4346,4670,4994,5318])
def walk2(s,p,w,steps=128,refine=8,tol=1.15,fall='black',stats=None):
    # A line ends where it crosses a surface: it goes from before it to behind it, and the surface lies at the line there (within tol). Where the surface
    # behind which the line goes is much nearer than the line, the line passes behind its outline and goes on.
    t0=exitT(p,w,s.lo,s.side); k0=1/np.maximum(t0,1e-3); n=len(w); done=np.zeros(n,bool); idx=np.zeros(n,int); P_=p[None]; firstOut=np.full(n,-1)
    def at(k): x=k[:,None]*P_+w; l=np.linalg.norm(x,axis=1); i=texel(x/l[:,None],s.N); return i,np.maximum(k/l,1e-9)
    i,line=at(k0); front=s.inv[i]<=line; near=~front&(s.inv[i]<=tol*line); done|=near; idx[near]=i[near]; firstOut[~front]=i[~front]; prev=k0.copy()
    for j in range(1,steps+1):
        k=k0*(1-j/steps); i,line=at(k); f=s.inv[i]<=line; c=~done&front&~f
        if c.any():
            q=np.nonzero(c)[0]; a,b=prev[q],k[q]; ib=i[q]
            for _ in range(refine):
                m=.5*(a+b); x=m[:,None]*P_+w[q]; l=np.linalg.norm(x,axis=1); im=texel(x/l[:,None],s.N); h=s.inv[im]>m/l; b=np.where(h,m,b); ib=np.where(h,im,ib); a=np.where(h,a,m)
            x=a[:,None]*P_+w[q]; la=a/np.linalg.norm(x,axis=1); hit=s.inv[ib]<=tol*np.maximum(la,1e-9); done[q[hit]]=True; idx[q[hit]]=ib[hit]; o=q[~hit]; firstOut[o]=np.where(firstOut[o]<0,ib[~hit],firstOut[o])
        c=~done&~front&~f&(s.inv[i]<=tol*line); done[c]=True; idx[c]=i[c]; front=f; prev=k
    sky=~done&front; iw=texel(w,s.N); L=np.where(done,s.L[idx],np.where(sky,s.L[iw],0.)); lost=~done&~front
    if fall=='end': L=np.where(lost,s.L[iw],L)
    if fall=='outline': L=np.where(lost,s.L[np.maximum(firstOut,0)],L)
    if stats is not None: stats.append(lost.mean())
    return L
def walk3(s,p,w,per=4.,most=32,refine=5,tol=1.15,count=None):
    # walk2 with the end's light for lost lines, and a step of `per` texels along the line's path over the cube (at most `most` steps)
    t0=exitT(p,w,s.lo,s.side); k0=1/np.maximum(t0,1e-3); x=k0[:,None]*p+w; cosa=np.clip((x*w).sum(1)/np.linalg.norm(x,axis=1),-1,1); n=np.clip(np.ceil(np.arccos(cosa)*s.N/1.5708/per),1,most).astype(int); out=np.zeros(len(w))
    if count is not None: count.append(n.mean())
    for m in np.unique(n): q=n==m; out[q]=walk2(s,p,w[q],steps=int(m),refine=refine,tol=tol,fall='end')
    return out
