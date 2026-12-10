import sys,numpy as np; from readout import decode
K=sys.argv[1]
for sc,g in (('orbitcabin',6),('cabin',0),('deck',0),('handoff540',0)):
    P=np.loadtxt(f'{K}/pts-{sc}.txt'); dec=lambda v:2**((v-.5)*16-g); L=np.array([.2126,.7152,.0722])
    print(sc,'\n cheb  map@point  store@point  in-box%  sky%  |  eye map   base    A     B   A-every | ratios to map@point: base A B')
    for b in (3,5,7,8,9,10,11,13,16):
        try: i=decode(f'{K}/ref-{sc}-{b}.png')
        except FileNotFoundError: continue
        h=i.shape[0]; top=i[h-28:h-4,100:-100].reshape(-1,3); low=i[h*5//8:h*7//8,100:-100,0]
        a,n,k=[dec(v) for v in np.median(top,axis=0)]; m=dec(np.median(low)); r=P[P[:,0]==b][0]
        print('%5.0f  %8.4f  %8.4f   %5.0f  %5.0f   | %8.4f  %s | %s'%(b,m,a,100*n/a,100*k/a,r[4],' '.join('%7.4f'%v for v in r[5:9]),' '.join('%6.2f'%(v/m) for v in r[5:8])),' to store:',' '.join('%6.2f'%(v/a) for v in r[5:8]))
