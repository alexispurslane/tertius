import numpy as np, sys
out=sys.argv[1]; W,H=640,360
for r in [64,97,128]:
  for k in ['pt','current','rays','split']:
    a=np.fromfile(f'{out}/edge/{k}-{r}.f32',dtype=np.float32).reshape(H,W)
    col=a[170:210,400]; print(r,k,'rows 185-193 at col 400:',' '.join(f'{v:.2f}' for v in a[185:194,400]))
