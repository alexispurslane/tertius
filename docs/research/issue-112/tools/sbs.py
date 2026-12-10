# sbs.py <out.jpg> <a.png> <b.png> [...]: side by side at 1280 wide each, 8 px of black between
import sys,numpy as np
from PIL import Image
ims=[Image.open(p).convert('RGB') for p in sys.argv[2:]]; z=(1280,720)
ims=[np.asarray(i if i.size==z else i.resize(z,Image.LANCZOS)) for i in ims]
q=np.zeros((720,8,3),'uint8'); o=[]
for i in ims: o+=[i,q]
Image.fromarray(np.hstack(o[:-1])).save(sys.argv[1],quality=92)
