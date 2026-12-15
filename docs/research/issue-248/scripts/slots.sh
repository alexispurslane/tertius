# The exit cabin's first bounce with the cone on base color slots lo..hi-1 only, 64 paths per point.
R=/tmp/claude-1000/r248; F=$R/dump-exit/renderer-0/frame-60; PT=$R/pts/bin/pt
run() { CONE=0.443 CONE_SLOTS=$1 nice -n 10 $PT $F irr $R/exit.rays $R/slots-$2.irr 64 2>/dev/null
  python3 -c "
import numpy as np; o=np.fromfile('$R/slots-$2.irr',np.float64).reshape(-1,16); print('$1', 'first %.4f'%o[:,2].mean(), 'all %.4f'%o[:,0].mean())"; }
for r in "$@"; do run $r ${r/:/-}; done
