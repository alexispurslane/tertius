import sys,os,numpy as np
sys.path.insert(0,os.environ['TOOLS'])
from common import Dump, LUM
d=Dump('orbitcabin')
P={'floor':(300,380,660,500),'back wall':(380,205,580,280),'ceiling':(330,40,630,120)}
raw=np.fromfile(f"{os.environ['S']}/pt8/dump/orbitcabin/base-023.bin",np.float32).reshape(720,1280,4)
for k,(x0,y0,x1,y1) in P.items():
    x0,y0,x1,y1=[round(v*4/3) for v in (x0,y0,x1,y1)]
    b=d.base[y0:y1,x0:x1]
    print(k,'base luma mean %.4f min %.4f max %.4f  rgb %s  raw byte mean %s'%((b@LUM).mean(),(b@LUM).min(),(b@LUM).max(),b.reshape(-1,3).mean(0).round(3),raw[y0:y1,x0:x1].reshape(-1,4).mean(0).round(1)))
