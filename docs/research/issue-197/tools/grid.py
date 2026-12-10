import sys
from PIL import Image, ImageDraw
# grid.py out cols w name=path...
out,cols,w=sys.argv[1],int(sys.argv[2]),int(sys.argv[3]); it=[a.split('=',1) for a in sys.argv[4:]]
ims=[Image.open(p).convert('RGB') for _,p in it]; h=ims[0].height*w//ims[0].width
rows=-(-len(it)//cols); g=Image.new('RGB',(cols*w,rows*(h+22)),(0,0,0)); d=ImageDraw.Draw(g)
for i,((n,_),im) in enumerate(zip(it,ims)):
    x,y=i%cols*w,i//cols*(h+22); g.paste(im.resize((w,h),Image.LANCZOS),(x,y+22)); d.text((x+6,y+5),n,fill=(255,255,255))
g.save(out,quality=92)
