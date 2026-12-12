# lampshape.py <label>=<raw> ...: the lamps' reflections above 50, 10 and 2.5 % of their window's peak: pixel count and
# columns x rows (mean of the two lamps), same windows as measure.py.
import sys,numpy as np
sys.path.insert(0,__import__('os').path.dirname(__file__)); import geom,measure
m=geom.floor_mask(100)
for arg in sys.argv[1:]:
    lab,f=arg.split('=',1); L=measure.lum(measure.load(f)); out=[]
    for share in (0.5,0.1,0.025):
        n=0; ext=[]
        for x in (-2.5,2.2):
            cx=int(round(geom.project([x,-1.575,-7.925],100)[0]))
            win=np.zeros_like(m); win[175:241,cx-30:cx+31]=True; win&=m
            pk=L[win].max(); ab=win&(L>share*pk); n+=int(ab.sum()); ys,xs=np.nonzero(ab); ext.append((len(set(xs)),len(set(ys))))
        out.append('%5d %4.1f*%4.1f'%(n,np.mean([e[0] for e in ext]),np.mean([e[1] for e in ext])))
    print('%-22s'%lab,' | '.join(out))
