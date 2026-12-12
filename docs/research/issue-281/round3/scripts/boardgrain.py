# boardgrain.py: the boarding floor's grain on the take's video (8-bit gray after tone mapping, fixed exposure -5.043):
# the mean |Y - its 5 x 5 box mean| over the floor beside the walker (rows 700-1060, columns 100-820 and 1100-1880), over
# the mean Y, for frames 70-81 and 120-131; also the step, the mean |Y(t+1) - Y(t)|, over the mean.
import subprocess, numpy as np
P='/tmp/claude-1000/-home-alexis--t3-worktrees-tertius-t3-79bae27f-e9dde9ea07f5a464/5369ec58-fe9a-43ba-b4b7-9915865e9603/scratchpad/281/takes'
def frames(t):
    raw=subprocess.run(['ffmpeg','-v','error','-i',f'{P}/board-{t}/board.mkv','-vf','format=gray','-f','rawvideo','-'],capture_output=True).stdout
    return np.frombuffer(raw,np.uint8).reshape(-1,1080,1920).astype(float)
def box(a,k):
    r=k//2; p=np.pad(a,r,mode='edge'); c=np.cumsum(np.cumsum(p,0),1); c=np.pad(c,((1,0),(1,0)))
    return (c[k:,k:]-c[:-k,k:]-c[k:,:-k]+c[:-k,:-k])/(k*k)
mask=np.zeros((1080,1920),bool); mask[700:1060,100:820]=True; mask[700:1060,1100:1880]=True
for t in ('main','fix'):
    v=frames(t)
    for a,b in ((70,81),(120,131)):
        g=[]; s=[]; m=[]
        for f in range(a,b+1):
            y=v[f]; g.append(np.abs(y-box(y,5))[mask].mean()); m.append(y[mask].mean())
            if f<b: s.append(np.abs(v[f+1]-y)[mask].mean())
        print(f'{t} frames {a}-{b}: mean {np.mean(m):.1f}, grain {np.mean(g)/np.mean(m):.4f}, step {np.mean(s)/np.mean(m):.4f}')
