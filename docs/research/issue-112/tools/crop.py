# crop.py <out> <gain> <stacked crops x0,y0,w,h;...> <png>...: one row per crop, one column per picture (coordinates at 1920 x 1080)
import sys,numpy as np; from PIL import Image
o,g=sys.argv[1],float(sys.argv[2]); R=[]
for c in sys.argv[3].split(';'):
    x,y,w,h=map(int,c.split(',')); R.append(np.hstack([np.asarray(Image.open(f).convert('RGB').resize((1920,1080),Image.LANCZOS).crop((x,y,x+w,y+h))) for f in sys.argv[4:]]))
Image.fromarray(np.clip(np.vstack(R)*g,0,255).astype('uint8')).save(o,quality=93)
