import numpy as np, sys
P=np.load(sys.argv[1],allow_pickle=True).item()
for key in sorted(P):
    if not any(key.endswith(k) for k in ['/pt','/truth','/current','/rays','/split']): continue
    d,p=P[key]; idx=[np.argmin(abs(d-x)) for x in range(-100,101,20)]
    print(f'{key:22}', ' '.join(f'{p[i]/p.max():.2f}' for i in idx))
