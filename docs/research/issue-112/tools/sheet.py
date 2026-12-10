import sys,numpy as np
from PIL import Image
S=sys.argv[1]; R=[]
for f in map(int,sys.argv[3].split(',')):
    R.append(np.hstack([np.asarray(Image.open(f'{S}/walk-{v}/cockpit-{f:06d}.png').convert('RGB').resize((800,450),Image.LANCZOS)) for v in sys.argv[4].split(',')]))
Image.fromarray(np.vstack(R)).save(sys.argv[2],quality=88)
