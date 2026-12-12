# crops.py: 3x crops per roughness, columns path trace | main 58eee5bde | fix (research-281-correction), rows panel edge,
# walk lamp, walk door edge, walk door foot (walk frame 56, the walked frame). Tone y = (kL)/(1+kL), gamma 1/2.2.
import numpy as np
from PIL import Image,ImageDraw,ImageFont
P='/tmp/claude-1000/-home-alexis--t3-worktrees-tertius-t3-79bae27f-e9dde9ea07f5a464/5369ec58-fe9a-43ba-b4b7-9915865e9603/scratchpad'
W,H=640,360
font=ImageFont.load_default(size=16)
def load(f): return np.nan_to_num(np.fromfile(f,dtype=np.float32).reshape(H,W,4))[...,:3]
def tone(a,k):
    x=np.clip(a*k,0,None); return ((np.clip(x/(1+x),0,1)**(1/2.2))*255+.5).astype(np.uint8)
rows=[('panel edge',(240,180,340,300),0.5,lambda r:(f'{P}/r281/out2/rgba/pt-{r}.raw',f'{P}/281/ev/main/panel/r{r}.raw',f'{P}/281/ev/fix/panel/r{r}.raw')),
      ('lamp',(165,140,250,215),0.533,None),('door edge',(225,160,305,270),0.533,None),('door foot',(255,150,385,205),0.533,None)]
walk=lambda r:(f'{P}/r281/out2/pt/pt-f56-r{r}.raw',f'{P}/281/ev/main/walk/r{r}/f56/walk.raw',f'{P}/281/ev/fix/walk/r{r}/f56/walk.raw')
for r in (64,97,128):
    tiles=[]
    for name,(x0,y0,x1,y1),k,files in rows:
        fs=(files or walk)(r)
        row=[]
        for lab,f in zip(('path trace','main','fix'),fs):
            y=tone(load(f),k)[y0:y1,x0:x1]
            im=Image.fromarray(y).resize(((x1-x0)*3,(y1-y0)*3),Image.NEAREST)
            d=ImageDraw.Draw(im); t=f'{lab}, {name}, {r/255:.2f}'
            d.rectangle([0,0,d.textlength(t,font=font)+8,22],fill=(0,0,0)); d.text((4,2),t,fill=(255,230,120),font=font)
            row.append(im)
        tiles.append(row)
    widths=[max(row[0].size[0] for row in tiles)]
    cw=max(t[0].size[0] for t in tiles); heights=[t[0].size[1] for t in tiles]
    sheet=Image.new('RGB',(3*cw+8,sum(heights)+4*(len(tiles)-1)),(60,60,60))
    yy=0
    for row,h in zip(tiles,heights):
        for i,im in enumerate(row): sheet.paste(im,(i*(cw+4),yy))
        yy+=h+4
    out=f'{P}/281/crops/crops-{r}.png'; sheet.save(out); print(out,sheet.size)
