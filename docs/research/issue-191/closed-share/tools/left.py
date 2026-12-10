# The taps that still scale by more than 5 and add more than 0.5 at frame 18: where they stand, and what their cone meets.
# For each tap: 64 rays from C's field point through random points of S's cell; each ray's first triangle takes the
# radiance of the nearest-facing plane of the cell that holds the hit ("traced"), to compare with the filled light.
from prep import *
from collections import Counter
v=V(18,sys.argv[1]); T,I=v.tris(); k=(I[:,2]==0)&np.isfinite(T).all((1,2)); T=T[k]; I=I[k]; k=I[:,1]!=97; T=T[k]; I=I[k]
e1=T[:,1]-T[:,0]; e2=T[:,2]-T[:,0]; Nn=np.cross(e1,e2); Nn/=np.maximum(np.linalg.norm(Nn,axis=1,keepdims=True),1e-12)
def first(o,w,far):
    lo=np.minimum(o,o+w*far); hi=np.maximum(o,o+w*far); m=near[((bmin[near]<=hi)&(bmax[near]>=lo)).all(1)]
    p=np.cross(w,e2[m]); det=(e1[m]*p).sum(1); ok=abs(det)>1e-12; inv=np.where(ok,1/np.where(ok,det,1),0); t0=o-T[m,0]; u=(t0*p).sum(1)*inv; q=np.cross(t0,e1[m]); vv=(q@w)*inv; t=(e2[m]*q).sum(1)*inv
    h=ok&(u>=0)&(vv>=0)&(u+vv<=1)&(t>1e-4)&(t<far)
    if not h.any(): return None
    j=np.where(h,t,1e9).argmin(); return m[j],t[j]
bmin=T.min(1); bmax=T.max(1); near=np.arange(len(T)); rng=np.random.default_rng(0)
rows=[]
for L in range(3):
    s=SIDE[L]; N=s**3; c=allcells(L); g=FIRST[L]+np.arange(N); G=v.grids[L]
    for d in range(32):
        st=STEP[d]; pd=st/abs(st).max(); TT=[tapw(st,i) for i in range(4)]; TT=[(w,o) for w,o in TT if w>0]
        ap=np.where(v.kept&(v.an[...,3]>0),np.maximum(v.an[...,:3]@pd/4096,0),0); wv=sum(w*((v.vis>>np.uint32(tvi(-o)))&1) for w,o in TT); rate=np.where(wv>1e-6,np.minimum(1,ap/np.maximum(wv,1e-6)),0)
        for w,o in TT:
            S=c+o; ok=((S>=0)&(S<s)).all(1); Sc=np.clip(S,0,s-1); sg=FIRST[L]+Sc[:,0]+s*(Sc[:,1]+s*Sc[:,2]); t=v.taps[tvi(-o)][g]
            ok&=((t[:,0]&0xffff)==0)&((t[:,1]>>8)&1==1); vs=(t[:,0]>>16)&63; E=np.zeros((N,3)); A=np.zeros(N)
            for k in range(6): r=np.where((vs>>k)&1==1,rate[sg,k],0); A+=r; E+=r[:,None]*v.bounce[sg,k,:3]
            ok&=(A>0)&(A<1); M=E/np.maximum(A,1e-9)[:,None]; hE=0*E; hA=0*A; hs=(t[:,1]>>9)&63
            for k in range(6): a=np.where((hs>>k)&1==1,np.minimum(1,ap[sg,k]),0); hA+=a; hE+=a[:,None]*np.minimum(v.bounce[sg,k,:3],M)
            kp=np.where(hA>0,np.minimum(1,(1-A)/np.maximum(hA,1e-9)),0); Fl=(E+kp[:,None]*hE)/np.maximum(A+kp*hA,1e-9)[:,None]
            add=w*((Fl-E)@LUM); sc=(Fl@LUM)/np.maximum(E@LUM,1e-12)
            for i in np.nonzero(ok&(add>.5)&(sc>5))[0]: rows.append((L,d,i,o,A[i],E[i]@LUM,Fl[i]@LUM,sg[i],vs[i],hs[i],[k for k in range(6) if ap[sg[i],k]>0 and not (vs[i]|hs[i])>>k&1]))
print('taps',len(rows),'distinct cells',len({(r[0],r[2]) for r in rows}))
cache={}
def escape(L,i):
    if (L,i) in cache: return cache[L,i]
    G=v.grids[L]; q=G[:3]+(allcells(L)[i]+.5+v.fp[FIRST[L]+i])*G[3]; n=0
    for _ in range(48):
        w=rng.normal(size=3); w/=np.linalg.norm(w); n+=first(q,w,60) is None
    cache[L,i]=(n/48,q); return cache[L,i]
cls=Counter(); inside=[]
for r in rows:
    L,d,i,o,A,E,Fl,sg,vs,hs,un=r; es,q=escape(L,i); G=v.grids[L]
    kind='outside (>15% of rays escape)' if es>.15 else 'inside'; cls[L,kind]+=1
    hitL=[];miss=0
    S=allcells(L)[i]+o
    for _ in range(24):
        p=G[:3]+(S+rng.random(3))*G[3]; w=p-q; n=np.linalg.norm(w); h=first(q,w/n,3*G[3])
        if h is None: miss+=1; continue
        x=q+w/n*h[1]; hc=np.floor((x-1e-4*w/n-G[:3])/G[3]).astype(int)
        if (hc<0).any() or (hc>=SIDE[L]).any(): continue
        gg=v.cell(L,hc); nn=Nn[h[0]]; nn=nn*-np.sign(nn@w); a=np.where(v.kept[gg],(v.an[gg,:,:3]/np.maximum(v.an[gg,:,3:],1))@nn,-2); j=a.argmax(); hitL.append(v.bounce[gg,j,:3]@LUM if a[j]>.5 else np.nan)
    hl=np.array(hitL) if hitL else np.array([np.nan]); tr=np.nanmean(hl)*(1-miss/24) if np.isfinite(hl).any() else np.nan
    inside.append((kind,L,round(A,3),round(E,2),round(Fl,2),round(float(tr),2),round(miss/24,2),allcells(L)[i].tolist(),d,len(un),es))
print(cls)
for kd in sorted({x[0] for x in inside}):
    z=[x for x in inside if x[0]==kd]; a=np.array([[x[3],x[4],x[5],x[6]] for x in z]); m=np.isfinite(a[:,2]); print(kd,len(z),'mean light: no fill %.2f, filled %.2f, traced %.2f, rays that leave %.2f'%tuple(a[m].mean(0)),'filled > 3x traced:',int((a[m,1]>3*a[m,2]+.1).sum()))
print(*sorted([x for x in inside if x[0]=='inside'],key=lambda x:-x[4])[:24],sep='\n')
