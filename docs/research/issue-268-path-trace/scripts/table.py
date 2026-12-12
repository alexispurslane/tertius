# table.py: every image's three widths and the lamps' halo, both roughnesses (run in pt268/, dev shell).
import sys,numpy as np
sys.path.insert(0,'.'); import measure,geom
m=geom.floor_mask(100)
def halo(L,share):
    n=0;cols=[]
    for x in (-2.5,2.2):
        cx=int(round(geom.project([x,-1.575,-7.925],100)[0])); win=np.zeros_like(m); win[175:241,cx-30:cx+31]=True; win&=m
        pk=L[win].max(); ab=win&(L>share*pk); n+=int(ab.sum()); cols.append(len(set(np.nonzero(ab)[1])))
    return n,np.mean(cols)
rows=[('main walk','main/{r}/walk'),('main still','main/{r}/still'),('main ray mean','main/{r}/raymean'),('fix walk','fix/{r}/walk'),('fix still','fix/{r}/still'),('fix ray mean','fix/{r}/raymean'),
 ('taps0 walk','taps0/{r}/walk'),('taps0 still','taps0/{r}/still'),('noise0 walk','noise0/{r}/walk'),('noise0 still','noise0/{r}/still'),('temporal0 walk','temporal0/{r}/walk'),('temporal0 still','temporal0/{r}/still'),
 ('handover0 walk','handover0/{r}/walk'),('handover0 still','handover0/{r}/still'),('handover0+taps0 walk','handover0+taps0/{r}/walk'),('handover0+taps0 still','handover0+taps0/{r}/still'),
 ('oneray walk','oneray/{r}/walk'),('oneray still','oneray/{r}/still'),('oneray ray mean','oneray/{r}/raymean'),('path trace','PT')]
for r,R in (('r26','r10'),('r51','r20')):
    print(f'== {R} ({r}/255), frame-100 pose')
    print('%-24s %7s %6s %9s %15s %15s'%('image','bottom','left','lamps50','lamps10 (cols)','lamps2.5 (cols)'))
    for lab,f in rows:
        path=f'trace/pt-{r}.raw' if f=='PT' else 'd/'+f.format(r=r)+'.raw'
        L=measure.lum(measure.load(path)); w=measure.widths(L); h10=halo(L,.1); h25=halo(L,.025)
        print('%-24s %7.1f %6.1f %9d %9d (%4.1f) %9d (%4.1f)'%(lab,w['bottom'],w['left'],w['lamps'],h10[0],h10[1],h25[0],h25[1]))
