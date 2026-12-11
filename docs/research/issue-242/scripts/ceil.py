# ceil.py: the trace's indirect light on the orbit ceiling patch, split by bounce (pt irr).
import sys,os,numpy as np
sys.path.insert(0,os.environ['TOOLS'])
from common import Dump,trace,points
d=Dump('orbitcabin')
ys,xs=np.meshgrid(np.arange(53,160,12),np.arange(440,840,12),indexing='ij'); ys,xs=ys.ravel(),xs.ravel()
o=trace('orbitcabin','irr',points(d,ys,xs),'ceil',int(sys.argv[1]),**({'NOSUN':'1'} if len(sys.argv)>2 else {})).reshape(-1,16)
ok=o[:,9]**2+o[:,10]**2+o[:,11]**2>0
o=o[ok]; print('points',ok.sum(),'normal y mean %.2f'%o[:,10].mean())
print('all %.4f se %.4f  one surface %.4f  up to two %.4f  direct %.4f'%(o[:,0].mean(),np.sqrt((o[:,1]**2).sum())/len(o),o[:,2].mean(),o[:,3].mean(),o[:,12].mean()))
