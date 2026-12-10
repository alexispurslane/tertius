import sys; B=sys.argv[1]; sys.path.insert(0,B+'/../floor-still/an')
from lib import *
src=open(B+'/truth.py').read(); exec(src[src.index('def hits'):src.index('tot={}')])
def near(tri,A,E): 
    lo=np.minimum(A,E)-.05; hi=np.maximum(A,E)+.05; return tri[(tri.max(1)>=lo).all(1)&(tri.min(1)<=hi).all(1)]
def vec(s): return np.array([s%3-1,s//3%3-1,s//9-1])
def W(v,L,q): return (v.grids[L][:3]+q*v.grids[L][3]).astype(float)
def line(v,L,c,s):
    """the line's points, rel. eye: inner taps, border taps and hand-overs"""
    S=c-vec(s); P=[W(v,L,c+.5+v.fp[v.cell(L,c)])]
    if s!=13 and (S>=0).all() and (S<SIDE[L]).all(): return P+[W(v,L,S+.5+v.fp[v.cell(L,S)])]
    if s!=13: P.append(W(v,L,S+.5))
    if L<2: g=v.grids[L+1]; q=np.clip(np.floor((P[-1]-g[:3])/g[3]),0,SIDE[L+1]-1); P.append(W(v,L+1,q+.5))
    return P
def crossed(tri,P): return any(len(hits(near(tri,a,b),a,b))>0 for a,b in zip(P[:-1],P[1:]))
def lev(g): return 2 if g>=8192 else (1 if g>=4096 else 0)
# 1. the ray test against the taps in general
rng=np.random.default_rng(1); b=V(74,B+'/dump-dfix'); tri=b.tris()[0].astype(float); p=(b.taps[...,0]&0xffff)/65535
for st in (0,1):
    w=np.argwhere((p>.5)==bool(st)); w=w[(w[:,0]!=13)&(w[:,1]>=8192)]; w=w[rng.choice(len(w),400,replace=False)]
    print('frame 74, 400 random 1 m taps that are','open' if st else 'closed',': a real surface crosses',sum(crossed(tri,line(b,2,b.coord(2,g),s)) for s,g in w))
# 2. border and hand-over taps that differ between the builds
r={}
for f in (20,40,60,74,76,78,80,82,95,110,122):
    a=V(f,B+'/dump-dbase'); b=V(f,B+'/dump-dfix'); tri=b.tris()[0].astype(float); pa=(a.taps[...,0]&0xffff)/65535; pb=(b.taps[...,0]&0xffff)/65535
    for s,g in np.argwhere(abs(pa-pb)>.5):
        L=lev(g); c=b.coord(L,g); S=c-vec(s)
        if s!=13 and (S>=0).all() and (S<SIDE[L]).all(): continue
        k=('opened' if pb[s,g]>pa[s,g] else 'closed','crossed' if crossed(tri,line(b,L,c,s)) else 'clear'); r[k]=r.get(k,0)+1
print('border and hand-over taps, fix against base, 11 frames',r)
# 3. 1 m taps that change over the 0.5 m snap, 73 to 74
for n in ('dbase','dfix'):
    a=V(73,B+'/dump-'+n); b=V(74,B+'/dump-'+n); tri=b.tris()[0].astype(float); pa=(a.taps[...,0]&0xffff)/65535; pb=(b.taps[...,0]&0xffff)/65535
    off=np.round(b.grids-a.grids,3)[:,:3]; print(n,'grid moves',off.tolist(),'1 m planes equal',(a.planes[8192:]==b.planes[8192:]).all()); r={}; ex=[]
    for s,g in np.argwhere(abs(pa-pb)>.5):
        if g<8192: continue
        c=b.coord(2,g); S=c-vec(s)
        if (S<0).any() or (S>=18).any(): continue
        P=line(b,2,c,s); k=('opens' if pb[s,g]>pa[s,g] else 'closes','crossed' if crossed(tri,P) else 'clear'); r[k]=r.get(k,0)+1
        face=[[round(float((W(v,2,c+.5+v.fp[g])-v.grids[1][:3])[i]/.5),3) for i in range(3)] for v in (a,b)]
        ex.append((k,c.tolist(),S.tolist(),'C in 0.5 m cells before/after',face,'own planes same',bool((a.planes[g]==b.planes[g]).all() and (a.planes[b.cell(2,S)]==b.planes[b.cell(2,S)]).all())))
    print(n,r); print(*ex[:40],sep='\n')
