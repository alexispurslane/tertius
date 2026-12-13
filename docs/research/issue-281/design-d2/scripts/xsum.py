# xsum.py: the X check's summary. Per tree, roughness and phase: the most top words per frame (fresh reflection, history
# reflection, short diffuse, short reflection), the sum of non-finite probe floats (fresh, history) and HDR values. Then
# per roughness the floor's change of the still mean from main against main's own phase noise.
import numpy as np, os, sys
X = sys.argv[1]; w, h = 640, 360
for t in ('fix', 'm5b'):
    for r in (0, 13, 26, 51):
        for k in (0, 1):
            f = f'{X}/{t}/r{r}-p{k}.txt'
            if not os.path.exists(f):
                continue
            rows = [l.split() for l in open(f)]
            a = np.array([[float(v) for v in l[1:]] for l in rows])
            print(f'{t} r{r:02d} p{k}: most top words {a[:,0].max():.0f} {a[:,1].max():.0f} {a[:,2].max():.0f} {a[:,3].max():.0f}; '
                  f'non-finite fresh {a[:,5].sum():.0f} history {a[:,6].sum():.0f} hdr {a[:,7].sum():.0f}; frames {len(a)}')
def lum(p):
    a = np.fromfile(p, dtype=np.float32).reshape(h, w, 4)[:, :, :3]
    return a @ np.array([0.2126, 0.7152, 0.0722])
for r in (0, 13, 26, 51):
    try:
        m0, m1, f0, f1 = (lum(f'{X}/{t}/r{r}-p{k}-still.raw') for t, k in (('m5b', 0), ('m5b', 1), ('fix', 0), ('fix', 1)))
    except FileNotFoundError:
        continue
    floor = slice(200, 360)
    def d(a, b):
        return float(np.abs(a[floor] - b[floor]).mean() / b[floor].mean())
    print(f'r{r:02d} still floor: fix-main {d(f0, m0):.4f} / {d(f1, m1):.4f}; main noise (p0-p1) {d(m0, m1):.4f}; fix noise {d(f0, f1):.4f}; '
          f'mean ratio fix/main {f0[floor].mean() / m0[floor].mean():.4f}')
