import sys,numpy as np
K,S=sys.argv[1:3]
for sc,N,g in (('orbitcabin',(0,1,0),6),('cabin',(0,1,0),0),('deck',(1,0,0),0),('handoff540',(0,1,0),0)):
    P=np.loadtxt(f'{K}/pts-{sc}.txt')
    for b in (3,5,7,8,9,10,11,13,16):
        r=P[P[:,0]==b]
        if not len(r): continue
        o=r[0,1:4]+0.1*np.array(N); c=-o
        print(f"{S}/ta {S}/short/{sc}.json {K}/ref-{sc}-{b} TERTIUS_RESEARCH_READ=7 'TERTIUS_RESEARCH_EYE_OFFSET={o[0]:.3f};{o[1]:.3f};{o[2]:.3f}' 'TERTIUS_RESEARCH_P={c[0]:.3f};{c[1]:.3f};{c[2]:.3f};{g};{N[0]};{N[1]};{N[2]}' --exposure 0 --bloom off")
