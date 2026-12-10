import sys,numpy as np
from PIL import Image,ImageDraw
B=sys.argv[1]; K=np.array([.2126,.7152,.0722]); F=lambda d,k:Image.open(f'{B}/film-{d}/cockpit-{k:06d}.png').convert('RGB')
for nm,(x,y) in {'R(1264,144)':(1264,144),'L(0,128)':(0,128)}.items():
    for d in ('main','base','face','base-off','face-off','base-nm','face-nm'): print(nm,f'{d:9s}',' '.join(f'{(np.asarray(F(d,k),float)@K)[y:y+16,x:x+16].mean():5.0f}' for k in range(69,90)))
fr=range(72,82); o=Image.new('RGB',(10*164,6*184),'white')
for r,(d,bx) in enumerate([(d,b) for b in ((1120,64,1280,240),(0,64,160,240)) for d in ('main','base','face')]):
    for c,k in enumerate(fr): o.paste(F(d,k).crop(bx),(c*164,r*184)); ImageDraw.Draw(o).text((c*164+3,r*184+2),f'{dict(main="main",base="before",face="after")[d]} {k}',fill='cyan')
o.save(f'{B}/edge-final.png')
