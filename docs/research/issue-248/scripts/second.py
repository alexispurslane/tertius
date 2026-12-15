import numpy as np
R = '/tmp/claude-1000/r248'
def load(n):
    o = np.fromfile(f'{R}/{n}.irr', np.float64).reshape(-1, 16)
    return o[(o[:, 9:12] != 0).any(1)]
def show(p, names):
    ref = load(names[0])
    for n in names:
        o = load(n)
        ra = o[:, 0] / np.maximum(ref[:, 0], 1e-12); rf = o[:, 2] / np.maximum(ref[:, 2], 1e-12)
        print(f'{n:22s} all {o[:,0].mean():.4f} (se {o[:,1].mean()/np.sqrt(len(o)):.4f})  first {o[:,2].mean():.4f}  later {o[:,0].mean()-o[:,2].mean():.4f}'
              f'  all/point {o[:,0].mean()/ref[:,0].mean():.4f}  first/point {o[:,2].mean()/max(ref[:,2].mean(),1e-12):.4f}  later/point {(o[:,0].mean()-o[:,2].mean())/(ref[:,0].mean()-ref[:,2].mean()):.4f}')
show('ceil', ['ceil-b64-point', 'ceil-b64-cone1', 'ceil-b64-coneall'])
show('floor', ['floor-b64-point', 'floor-b64-cone1', 'floor-b64-coneall'])
for o in ['2.5', '5', '7.5']:
    show('ceil', [f'ceil-o{o}-point', f'ceil-o{o}-cone1'])
