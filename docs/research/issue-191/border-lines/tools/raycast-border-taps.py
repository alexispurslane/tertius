# The border and hand-over taps that a real surface crosses, and that each build leaves open: all of them, then the ones that differ.
import sys; B=sys.argv[1]
src=open(B+'/raycast.py').read(); exec(src[:src.index('# 1. the ray test')])
tot={}
for f in map(int,sys.argv[2:]):
    a=V(f,B+'/dump-dbase'); b=V(f,B+'/dump-dfix'); tri=b.tris()[0].astype(float); pa=(a.taps[...,0]&0xffff)/65535>.5; pb=(b.taps[...,0]&0xffff)/65535>.5
    n=dict(lines=0,crossed=0,base_open=0,fix_open=0,clear=0,base_shut=0,fix_shut=0)
    for L in (0,1):
        N=SIDE[L]
        for g in range(FIRST[L],FIRST[L]+N**3):
            c=b.coord(L,g)
            if not ((c==0)|(c==N-1)).any(): continue
            for s in range(27):
                S=c-vec(s)
                if s!=13 and (S>=0).all() and (S<N).all(): continue
                if s==13 and not(pa[s,g]!=pb[s,g]) and f not in (74,): pass
                P=line(b,L,c,s); x=crossed(tri,P); n['lines']+=1
                if x: n['crossed']+=1; n['base_open']+=pa[s,g]; n['fix_open']+=pb[s,g]
                else: n['clear']+=1; n['base_shut']+=not pa[s,g]; n['fix_shut']+=not pb[s,g]
                if pa[s,g]!=pb[s,g] and x and pb[s,g]:
                    h=[hits(near(tri,p,q),p,q).round(3).tolist() for p,q in zip(P[:-1],P[1:])]
                    # in how many of the 8 shifts by 1 mm does a surface still cross the line
                    k=sum(crossed(tri,[p+np.array([i&1,i>>1&1,i>>2])*.002-.001 for p in P]) for i in range(8))
                    print('  frame',f,'L',L,'cell',c.tolist(),'slot',s,'hits per piece',h,'of 8 shifts',k,'ends in cells of L',[((p-b.grids[L][:3])/b.grids[L][3]).round(3).tolist() for p in P],flush=True)
    print('frame',f,{k:int(v) for k,v in n.items()},flush=True)
    for k,v in n.items(): tot[k]=tot.get(k,0)+int(v)
print('all',tot)
