# pfgrain.py: the grain of ScreenProbeRenderTests' floor test (mean |L - its 5x5 box mean| over the rows from the middle to
# the bottom quarter, over the mean L), on main and the fix, after 16 and 256 frames, and split into edge and off-edge
# pixels. An edge pixel is one where the 256-frame image's own 5x5 box differs from it by more than 2 % of the mean:
# structure that a converged image keeps.
import numpy as np
P='/tmp/claude-1000/-home-alexis--t3-worktrees-tertius-t3-79bae27f-e9dde9ea07f5a464/5369ec58-fe9a-43ba-b4b7-9915865e9603/scratchpad/281'
W,H=320,180
def lum(f):
    a=np.nan_to_num(np.fromfile(f,np.float32).reshape(H,W,4)); return 0.2126*a[...,0]+0.7152*a[...,1]+0.0722*a[...,2]
def dev(L):
    d=np.zeros((H,W))
    for y in range(H//2,3*H//4):
        for x in range(2,W-2):
            d[y,x]=abs(L[y,x]-L[y-2:y+3,x-2:x+3].mean())
    return d
rows=slice(H//2,3*H//4); cols=slice(2,W-2)
for t in ('main','fix'):
    L16=lum(f'{P}/ev/{t}/probefloor/f16.raw'); L256=lum(f'{P}/ev/{t}/probefloor/f256.raw')
    d16=dev(L16)[rows,cols]; d256=dev(L256)[rows,cols]; s16=L16[rows,cols].sum(); s256=L256[rows,cols].sum()
    edge=d256>0.02*L256[rows,cols].mean()
    print(f'{t}: grain after 16 frames {d16.sum()/s16:.5f}, after 256 frames {d256.sum()/s256:.5f}; '
          f'edge pixels {edge.mean()*100:.1f} % of the region hold {d16[edge].sum()/d16.sum()*100:.0f} % of the 16-frame grain; '
          f'16-frame grain off the edges {d16[~edge].sum()/s16:.5f}, on the edges {d16[edge].sum()/s16:.5f}')
