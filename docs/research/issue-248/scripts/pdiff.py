# pdiff.py <dir>: the probes' per-pixel diffuse irradiance over pi (ReadScreenProbeDiffuse, physical units) on the
# ceiling and floor patches, over the dumped frames 40..196 step 6.
import sys, numpy as np
LUM=np.array([.2126,.7152,.0722]); D=sys.argv[1]
P={'ceiling':(330,40,630,120),'floor':(300,380,660,500)}
for k,(x0,y0,x1,y1) in P.items():
    x0,y0,x1,y1=[round(v*4/3) for v in (x0,y0,x1,y1)]
    v=[]
    for f in range(40,197,6):
        a=np.fromfile(f'{D}/pdiffuse-{f:03d}.bin',np.float32)
        a=a.reshape(720,1280,4)
        v.append((a[y0:y1,x0:x1,:3]@LUM).mean())
    v=np.array(v)
    print(f'{D.split("/")[-1]} {k}: E/pi {v.mean():.4f} sd over frames {v.std(ddof=1):.4f} se {v.std(ddof=1)/np.sqrt(len(v)):.4f} n {len(v)}')
