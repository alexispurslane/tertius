# video.py: the 0.38 walk film, main left and the fix right, toned as sheet.py does (k 0.533), and walk minus still.
import sys,os,numpy as np
from PIL import Image
sys.path.insert(0,'/tmp/claude-1000/-home-alexis--t3-worktrees-tertius-t3-79bae27f-e9dde9ea07f5a464/5369ec58-fe9a-43ba-b4b7-9915865e9603/scratchpad/pt268')
import geom
P='/tmp/claude-1000/-home-alexis--t3-worktrees-tertius-t3-79bae27f-e9dde9ea07f5a464/5369ec58-fe9a-43ba-b4b7-9915865e9603/scratchpad/281'
W,H=640,360
def load(f): return np.nan_to_num(np.fromfile(f,dtype=np.float32).reshape(H,W,4))[...,:3]
def tone(a,k=0.533):
    x=np.clip(a*k,0,None); return ((np.clip(x/(1+x),0,1)**(1/2.2))*255+.5).astype(np.uint8)
def lum(a): return 0.2126*a[...,0]+0.7152*a[...,1]+0.0722*a[...,2]
if sys.argv[1]=='frames':
    out=P+'/video/frames'; os.makedirs(out,exist_ok=True)
    for f in range(101):
        a=load(f'{P}/ev/main/walk/r97/f100/film/f{f:03d}.raw'); b=load(f'{P}/ev/fix/walk/r97/f100/film/f{f:03d}.raw')
        Image.fromarray(np.concatenate([tone(a),tone(b)],1)).save(f'{out}/f{f:03d}.png')
    print('frames written')
else:
    print('walk minus still on the floor, as shares of the still floor mean light: mean |walk - still|, mean (walk - still)')
    for r in (64,97,128):
        for f in (48,52,56,100):
            m=geom.floor_mask(f)
            row=[]
            for t in ('main','fix'):
                d=f'{P}/ev/{t}/walk/r{r}/f{f}'
                if not os.path.exists(d+'/walk.raw'): row.append('missing'); continue
                w=lum(load(d+'/walk.raw'))[m]; s=lum(load(d+'/still.raw'))[m]
                row.append(f'{t} {np.abs(w-s).mean()/s.mean():.4f} {(w-s).mean()/s.mean():+.4f}')
            print(f'roughness {r/255:.2f} frame {f}: '+'  '.join(row))
