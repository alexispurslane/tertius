import numpy as np, sys
L=sys.argv[1]
for r in [64,77,97,115,128]:
    w=np.clip((0.5-r/255)/0.35,0,1)
    a=np.fromfile(f'{L}/rays/r{r}/still.raw',np.float32); b=np.fromfile(f'{L}/current/r{r}/still.raw',np.float32)
    (w*a+(1-w)*b).astype(np.float32).tofile(f'{L}/A-{r}.raw')
