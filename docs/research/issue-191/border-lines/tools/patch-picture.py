import sys,numpy as np
from PIL import Image,ImageDraw,ImageFont
B,a,b,m,title,out=sys.argv[1:7]; W=np.array([.2126,.7152,.0722])
R=[('Before (17fa3e53d)',f'{B}/film-{a}','#c0392b'),('After',f'{B}/film-{b}','#1f6fb2'),('Main',f'{B}/film-{m}','#555555')]
fr=range(73,79); box=(240,540,560,700); cw,ch=320,160; H=3*(ch+24)+340; o=Image.new('RGB',(6*(cw+6)+6,H),'white'); g=ImageDraw.Draw(o); ft=ImageFont.load_default(16); P={}
for y,(n,d,c) in enumerate(R):
    P[n]=[(np.asarray(Image.open(f'{d}/cockpit-{k:06d}.png').convert('RGB'),float)@W)[576:676,332:428].mean() for k in range(69,89)]
    for x,k in enumerate(fr):
        o.paste(Image.open(f'{d}/cockpit-{k:06d}.png').convert('RGB').crop(box),(6+x*(cw+6),y*(ch+24)+22)); g.text((8+x*(cw+6),y*(ch+24)+2),(n+', ' if x==0 else '')+f'frame {k}',fill='black',font=ft)
        g.rectangle((6+x*(cw+6)+92,y*(ch+24)+22+36,6+x*(cw+6)+188,y*(ch+24)+22+136),outline='cyan')
T=3*(ch+24)+50; X=lambda k:90+(k-69)*88; Y=lambda v:T+240-(v-75)*240/65
g.text((10,T-36),f'Mean luma of the boxed patch (levels of 255), by frame. {title}',fill='black',font=ft)
for v in (80,100,120,140): g.line((X(69),Y(v),X(88),Y(v)),fill='#dddddd'); g.text((50,Y(v)-9),str(v),fill='black',font=ft)
for k in range(69,89): g.text((X(k)-8,T+245),str(k),fill='black',font=ft)
g.line((X(73.5),T,X(73.5),T+240),fill='#999999'); g.text((X(73.5)+4,T+216),'0.5 m grid snaps',fill='#555555',font=ft)
for (n,d,c),yy in zip(R,(14,-26,-26)):
    p=[(X(69+i),Y(v)) for i,v in enumerate(P[n])]; g.line(p,fill=c,width=3); [g.ellipse((u-4,v-4,u+4,v+4),fill=c) for u,v in p]; g.text((p[10][0],p[10][1]+yy),n,fill=c,font=ft)
o.save(f'{B}/{out}')
