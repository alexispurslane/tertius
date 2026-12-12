# posecheck.py: are the old v268 dumps at the fresh dumps' pose? Compares row and column profiles.
import sys,numpy as np
sys.path.insert(0,sys.argv[1]); import measure
P=sys.argv[2]; D=sys.argv[1]+'/d'
L=lambda f: measure.lum(measure.load(f))
def prof(a): return a[:,300:341].mean(1)
pairs=[('old main r10 100.raw',f'{P}/v268/main/r10/100.raw','fresh main walk r26',f'{D}/main/r26/walk.raw'),
       ('old green r10 100.raw',f'{P}/v268/green-sg075/r10/100.raw','fresh fix walk r26',f'{D}/fix/r26/walk.raw'),
       ('old green r10 settled100',f'{P}/v268/green-sg075/r10/settled100.raw','fresh fix still r26',f'{D}/fix/r26/still.raw'),
       ('old green r10 truth100',f'{P}/v268/green-sg075/r10/truth100.raw','fresh fix raymean r26',f'{D}/fix/r26/raymean.raw'),
       ('old green r10 truth100',f'{P}/v268/green-sg075/r10/truth100.raw','fresh fix still r26',f'{D}/fix/r26/still.raw')]
for a,fa,b,fb in pairs:
    A,B=L(fa),L(fb); pa,pb=prof(A),prof(B)
    # best vertical shift of the column-band profile over rows 150..340
    best=min(range(-15,16),key=lambda s: np.abs(np.roll(pa,s)[150:340]-pb[150:340]).sum())
    print(f'{a:26s} vs {b:22s}: mean |diff| {np.abs(A-B).mean():.4f}, max {np.abs(A-B).max():.2f}, best row shift {best:+d}, equal {np.array_equal(A,B)}')
    print('   bottom/left/lamps', {k:round(float(v),1) for k,v in measure.widths(A).items() if k in ('bottom','left','lamps','bottom90')}, {k:round(float(v),1) for k,v in measure.widths(B).items() if k in ('bottom','left','lamps','bottom90')})
