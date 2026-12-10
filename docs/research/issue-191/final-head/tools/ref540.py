# ref540.py <#197's takes>: the light on the shadowed ground at tick 540 over #197's reference, the far store captured at
# the ground point (direct light and one bounce). Light is irradiance over pi. Main and new are criteria.md's row / 0.4.
import sys,numpy as np
sys.path.insert(0,'docs/research/issue-189/tools')
from readout import decode
main={5:.4753,6:.4879,7:.7108,8:.8877,9:.8877}; new={5:2.7248,6:2.1946,7:1.3159,8:.8878,9:.8877}
P=np.loadtxt(sys.argv[1]+'/pts-handoff540.txt')
for b in (3,5,6,7,8,9):
    try: i=decode(f'{sys.argv[1]}/ref-handoff540-{b}.png')
    except FileNotFoundError: continue
    h=i.shape[0]; s=2**((np.median(i[h-28:h-4,100:-100,0])-.5)*16); r=P[P[:,0]==b]
    print(b,'m reference %.2f'%s,'#197 branch/ref %.2f'%(r[0,5]/s) if len(r) else '', 'main/ref %.2f new/ref %.2f'%(main[b]/.4/s,new[b]/.4/s) if b in main else '')
