# grid.py <out.jpg> <columns> <width> <png>...: pictures in rows
import sys,numpy as np; from PIL import Image
o,c,w=sys.argv[1],int(sys.argv[2]),int(sys.argv[3]); I=[Image.open(f).convert('RGB') for f in sys.argv[4:]]
I=[np.asarray(i.resize((w,i.height*w//i.width),Image.LANCZOS)) for i in I]; I+= [np.zeros_like(I[-1])]*(-len(I)%c)
Image.fromarray(np.vstack([np.hstack(I[k:k+c]) for k in range(0,len(I),c)])).save(o,quality=92)
