import os; from PIL import Image, ImageDraw
S=os.environ['S']; C=S+'/takes/ceil'
for sc,(x,y,w,h) in {'orbitcabin':(200,640,1520,330),'cabin':(380,520,700,330),'w30':(540,380,840,420)}.items():
    g=Image.new('RGB',(w*2,(h+24)*2)); d=ImageDraw.Draw(g)
    for i,(n,f) in enumerate((('main','m.png'),("#191's branch",'o.png'),('A, eye only','n.png'),('ceiling of A, eye only','c.mean.png'))):
        X,Y=i%2*w,i//2*(h+24); g.paste(Image.open(f'{C}/{sc}-{f}').convert('RGB').crop((x,y,x+w,y+h)),(X,Y+24)); d.text((X+6,Y+6),n,fill='white')
    g.save(f'{S}/crop-{sc}.png')
