# demod.py <stops> <dir/prefix> <n> <r> <g> <b>: the ceiling patch's probe view divided by the ceiling's diffuse color per
# channel, then luma: the probes' E/pi. Blocks of 40 frames from frame 40.
import sys, os, numpy as np
R="/home/alexis/.t3/worktrees/tertius/issue-248-earth-hit-light/docs/research/issue-242/scripts"
exec(open(os.path.join(R,'lin.py')).read().split("P={")[0])
stops=float(sys.argv[1]); pre=sys.argv[2]; n=int(sys.argv[3]); alb=np.array([float(v) for v in sys.argv[4:7]])
x0,y0,x1,y1={'ceiling':(330,40,630,120),'floor':(300,380,660,500)}[sys.argv[7] if len(sys.argv)>7 else 'ceiling']
v=[]; raw=[]
for i in range(n):
    r=linear(f'{pre}-{i:06d}.png',stops)[y0:y1,x0:x1].reshape(-1,3).mean(0)
    v.append((r/alb)@LUM); raw.append(r@LUM)
v=np.array(v); raw=np.array(raw)
b=np.array([v[s:s+40].mean() for s in range(40,n-39,40)])
print(f'{pre}: view {raw[40:].mean():.4f}  E/pi {v[40:].mean():.4f} se {b.std(ddof=1)/np.sqrt(len(b)):.4f} (blocks {len(b)}); frames 8-23 E/pi {v[8:24].mean():.4f}')
