# sheet.py <out.png> <exposure factor> <crop x0,y0,x1,y1 or -> <scale> <label>=<raw> ...
# Panels in a 2-column grid at native exposure: y = (k L) / (1 + k L) per channel, then gamma 1/2.2. A label on each panel.
# A raw named with the prefix "floor:" keeps the floor pixels only and takes the other pixels from the raw after "|".
import sys,numpy as np
from PIL import Image,ImageDraw,ImageFont
sys.path.insert(0,__import__('os').path.dirname(__file__))
import geom,measure
out,k,crop,scale=sys.argv[1],float(sys.argv[2]),sys.argv[3],int(sys.argv[4])
font=ImageFont.load_default(size=18)
mask=geom.floor_mask(100)
panels=[]
for arg in sys.argv[5:]:
    lab,f=arg.split('=',1)
    if f.startswith('floor:'):
        a,b=f[6:].split('|'); img=np.where(mask[...,None],measure.load(a),measure.load(b))
    else: img=measure.load(f)
    x=np.clip(img*k,0,None); y=np.clip(x/(1+x),0,1)**(1/2.2); y=(y*255+.5).astype(np.uint8)
    if crop!='-':
        x0,y0,x1,y1=map(int,crop.split(',')); y=y[y0:y1,x0:x1]
    im=Image.fromarray(y).resize((y.shape[1]*scale,y.shape[0]*scale),Image.NEAREST)
    d=ImageDraw.Draw(im); d.rectangle([0,0,d.textlength(lab,font=font)+10,26],fill=(0,0,0)); d.text((5,3),lab,fill=(255,230,120),font=font)
    panels.append(im)
w,h=panels[0].size; cols=2; rows=(len(panels)+1)//2
sheet=Image.new('RGB',(cols*w+(cols-1)*4,rows*h+(rows-1)*4),(60,60,60))
for i,p in enumerate(panels): sheet.paste(p,((i%cols)*(w+4),(i//cols)*(h+4)))
sheet.save(out); print(out,sheet.size)
