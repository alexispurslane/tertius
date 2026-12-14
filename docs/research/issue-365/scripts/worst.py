# worst.py <a.mkv> <b.mkv> W H: per frame share of pixels whose largest channel differs by more than 8 levels; prints the 5 worst frames
import sys, subprocess, numpy as np
a,b,W,H=sys.argv[1],sys.argv[2],int(sys.argv[3]),int(sys.argv[4])
def frames(f):
    p=subprocess.Popen(['ffmpeg','-loglevel','error','-i',f,'-f','rawvideo','-pix_fmt','rgb24','-'],stdout=subprocess.PIPE)
    n=W*H*3
    while True:
        buf=p.stdout.read(n)
        if len(buf)<n: return
        yield np.frombuffer(buf,np.uint8).reshape(H,W,3).astype(np.int16)
res=[]
for i,(x,y) in enumerate(zip(frames(a),frames(b))):
    d=np.abs(x-y).max(axis=2)
    res.append((float((d>8).mean()*100),i,float(d.max())))
for r in sorted(res,reverse=True)[:5]: print(f'frame {r[1]}: {r[0]:.3f}% over 8 levels, largest {r[2]:.0f}')
