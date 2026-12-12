# measure.py: the three widths of the doorway walk's frame-100 floor, the same code for every image.
#   python3 measure.py <roughness255> <label>=<raw> ...   (raw: 640 x 360 RGBA float32, rows from the top)
# Prints one row per image. Import it for `widths(lum, frame)` and `load(path)`.
import sys,numpy as np
sys.path.insert(0,__import__('os').path.dirname(__file__))
import geom
H,W=360,640
def load(f): return np.nan_to_num(np.fromfile(f,dtype=np.float32).reshape(H,W,4))[...,:3]
def lum(a): return 0.2126*a[...,0]+0.7152*a[...,1]+0.0722*a[...,2]
def crossing(t,p,level):
    # the first place along t where p falls through `level`, linearly interpolated
    for i in range(1,len(p)):
        if p[i]<level<=p[i-1] or p[i]<=level<p[i-1]:
            return t[i-1]+(p[i-1]-level)/(p[i-1]-p[i])*(t[i]-t[i-1])
    return np.nan
def edge_width(t,p,inside,outside):
    # 10-to-90 % width of a falling profile p(t), between the mean levels over the index windows `inside` and `outside`
    hi=p[inside].mean(); lo=p[outside].mean()
    a=crossing(t,p,lo+0.9*(hi-lo)); b=crossing(t,p,lo+0.1*(hi-lo))
    return abs(b-a),a,b,hi,lo
BOTTOM_COLS=(300,341)          # columns averaged for the bottom edge (door reflection spans 256..384)
BOTTOM_ROWS=(250,341)          # rows of the profile; edge predicted at row 294.8
LEFT_ROWS=(225,256)            # rows averaged for the left edge, each aligned to the predicted edge column
LAMP_HALF=30; LAMP_ROWS=(175,241)
def widths(L,frame=100):
    # bottom edge: mean over BOTTOM_COLS per row, rows BOTTOM_ROWS; inside = rows 265..274, outside = rows 320..329
    ys=np.arange(*BOTTOM_ROWS); p=L[ys][:,BOTTOM_COLS[0]:BOTTOM_COLS[1]].mean(1)
    wb,a,b,hi,lo=edge_width(ys,p,(ys>=265)&(ys<275),(ys>=320)&(ys<330))
    # left edge: per row y in LEFT_ROWS, the predicted edge column x_e(y) (mirror of the door's left side x = -1.2);
    # the profile at x_e + t, t = -30..30 in steps of 0.25, interpolated; inside t in [10, 20], outside t in [-20, -10].
    # The profile runs from inside (t = +30) to outside (t = -30).
    t=np.arange(30,-30.01,-0.25); prof=np.zeros_like(t)
    for y in range(*LEFT_ROWS):
        # the door's mirror line: project two points and solve for the column at this row
        p1=geom.project([-1.2,-1.5,-8.0],frame); p2=geom.project([-1.2,-4.0,-8.0],frame)
        xe=p1[0]+(y+0.5-p1[1])/(p2[1]-p1[1])*(p2[0]-p1[0])
        xs=xe+t-0.5   # pixel centres sit at x + 0.5
        prof+=np.interp(xs,np.arange(W),L[y])
    prof/=LEFT_ROWS[1]-LEFT_ROWS[0]
    wl,la,lb,lhi,llo=edge_width(t,prof,(t>=10)&(t<=20),(t>=-20)&(t<=-10))
    # lamps: floor pixels (analytic mask) within 30 columns of each lamp's mirror centre and rows LAMP_ROWS, above half
    # of that window's peak; the two lamps summed. lampw / lamph: the columns / rows that hold such pixels, mean of the lamps
    m=geom.floor_mask(frame); n=0; peaks=[]; ext=[]
    for x in (-2.5,2.2):
        cx=int(round(geom.project([x,-1.575,-7.925],frame)[0]))
        win=np.zeros_like(m); win[LAMP_ROWS[0]:LAMP_ROWS[1],cx-LAMP_HALF:cx+LAMP_HALF+1]=True; win&=m
        pk=L[win].max(); peaks.append(pk); above=win&(L>0.5*pk); n+=int(above.sum())
        ys,xs=np.nonzero(above); ext.append((len(set(xs)),len(set(ys))))
    return dict(bottom=wb,bottom90=a,bottom10=b,bhi=hi,blo=lo,left=wl,left90=la,left10=lb,lhi=lhi,llo=llo,lamps=n,peaks=peaks,lampw=np.mean([e[0] for e in ext]),lamph=np.mean([e[1] for e in ext]))
if __name__=='__main__':
    print('%-28s %7s %14s %7s %14s %6s %9s %s'%('image','bottom','rows 90/10%','left','t 90/10%','lamps','lamp w*h','levels'))
    for arg in sys.argv[2:]:
        lab,f=arg.split('=',1); r=widths(lum(load(f)))
        print('%-28s %7.1f %6.1f/%6.1f %7.1f %6.1f/%6.1f %6d %4.1f*%4.1f  bottom hi %.3f lo %.3f, left hi %.3f lo %.3f, lamp peaks %.1f %.1f'%(lab,r['bottom'],r['bottom90'],r['bottom10'],r['left'],r['left90'],r['left10'],r['lamps'],r['lampw'],r['lamph'],r['bhi'],r['blo'],r['lhi'],r['llo'],*r['peaks']))
