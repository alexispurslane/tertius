import sys,numpy as np
K,S=sys.argv[1:3]; P=np.loadtxt(f'{K}/pts-w30.txt'); q=[]
for b in (3,5,6,7,8,9,10,11,12,13,16):
    r=P[P[:,0]==b]
    if not len(r): continue
    o=r[0,1:4]+np.array([0,.1,0]); c=-o
    q.append(f"{S}/ta {S}/short/w30.json {K}/ref-w30-{b} TERTIUS_RESEARCH_READ=7 'TERTIUS_RESEARCH_EYE_OFFSET={o[0]:.3f};{o[1]:.3f};{o[2]:.3f}' 'TERTIUS_RESEARCH_P={c[0]:.3f};{c[1]:.3f};{c[2]:.3f};0;0;1;0' --exposure 0 --bloom off")
open(f'{S}/qw30r','w').write('\n'.join(q)+'\n'); print(len(q))
