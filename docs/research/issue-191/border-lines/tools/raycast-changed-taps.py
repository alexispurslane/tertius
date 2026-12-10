# The taps that differ between two builds' dumps, by level, kind and whether a real surface crosses the line.
import sys; B,x,y=sys.argv[1:4]
src=open(B+'/raycast.py').read(); exec(src[:src.index('# 1. the ray test')])
r={}
for f in (20,40,60,73,74,78,82,95,110,122):
    a=V(f,f'{B}/dump-{x}'); b=V(f,f'{B}/dump-{y}'); tri=b.tris()[0].astype(float); pa=(a.taps[...,0]&0xffff)/65535; pb=(b.taps[...,0]&0xffff)/65535; q={}
    if not (a.planes==b.planes).all(): print('planes differ',f)
    for s,g in np.argwhere(abs(pa-pb)>.5):
        L=lev(g); c=b.coord(L,g); S=c-vec(s); kind='hand-over' if s==13 else 'inner' if (S>=0).all() and (S<SIDE[L]).all() else 'border'
        P=line(b,L,c,s); X=crossed(tri,P)
        if not X and kind!='x':
            # the share of 8 lines 2 cm off that a surface crosses
            near8=sum(crossed(tri,[p+(np.array([i&1,i>>1&1,i>>2])*2-1)*.0115 for p in P]) for i in range(8))>0
            X2='clear, a surface within 2 cm' if near8 else 'clear'
        else: X2='crossed'
        k=(L,kind,'opened' if pb[s,g]>pa[s,g] else 'closed',X2); q[k]=q.get(k,0)+1; r[k]=r.get(k,0)+1
        if L==2 and f==74: print('   ',c.tolist(),S.tolist(),k,'planes of C',int(b.kept[g].sum()),'dropped',int(b.dropped[g]))
    print('frame',f,sorted(q.items()),flush=True)
print('ALL'); [print('  ',k,v) for k,v in sorted(r.items())]
