R=/tmp/claude-1000/r248; F=$R/dump-exit/renderer-0/frame-60; PT=$R/pt/pt
python3 $R/rays.py $F all 30 $R/exit.rays
nice -n 10 $PT $F irr $R/exit.rays $R/exit-point.irr 256 2> $R/exit-point.err
CONE=0.443 CONE_LATER=0.8 nice -n 10 $PT $F irr $R/exit.rays $R/exit-cone.irr 256 2> $R/exit-cone.err
python3 - <<'PY'
import numpy as np
R='/tmp/claude-1000/r248'
L=np.array([.2126,.7152,.0722])
for n in ('point','cone'):
    o=np.fromfile(f'{R}/exit-{n}.irr',np.float64).reshape(-1,16)
    ok=o[:,0]>=0
    print(n,'points',len(o),'all %.4f'%o[:,0].mean(),'se %.4f'%(np.sqrt((o[:,1]**2).sum())/len(o)),'first %.4f'%o[:,2].mean())
PY
echo done > $R/exitpt.exit
