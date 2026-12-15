import numpy as np
R='/tmp/claude-1000/r248'
for v in ['cone','point']:
    o=np.fromfile(f'{R}/ceil-bl-{v}.irr',np.float64).reshape(-1,16); o=o[(o[:,9:12]!=0).any(1)]
    f,b=o[:,2].mean(),o[:,13].mean()
    print(f'{v}: first bounce E/pi {f:.4f}  band-limited (bands 0-2) {b:.4f}  share {b/f:.4f}')
