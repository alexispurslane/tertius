# rows.py <samples>: the path-traced reference at the floor rows and at wall and ceiling points past the reach, beside the old
# reference and the builds' readouts (read 1). Points: medians over 28 x 8 pixels or 12 x 12 pixels of the readout's frame.
from common import *
ns=sys.argv[1]  # 0 reads the last run's traced light again
NAMES='o','a','n','b','c'; PIC=lambda K,sc,v:f'{S}/takes/ceil/{sc}-c-r1.png' if v=='c' else f'{K}/{sc}-{v}-r1.png'
for sc,(K,g,N,lo,hi,x0,x1) in SC.items():
    d=Dump(sc); N=np.array(N,float); dec=lambda v:2**((v-.5)*16-g); R={v:decode(PIC(K,sc,v)) for v in NAMES}
    h,w=R['o'].shape[:2]; f=w//W if w%W==0 else None; ch=R['o'][...,2]*32
    p=(decode(f'{K}/{sc}-o-r4.png')-.5)*64; fr=decode(f'{K}/{sc}-o-r5.png')*2; p=np.round((p-fr)/2)*2+fr; n=decode(f'{K}/{sc}-o-r6.png')[...,:2]*2-1
    yy,xx=np.mgrid[0:h,0:w]; cx=(x1+(x0-x1)*yy/h)*w; on=(np.abs(xx-cx)<14)&(np.abs(n-N[:2]).max(axis=2)<.12)&(-(p@N)>lo)&(-(p@N)<hi)
    pts=[]; lab=[]; val=[]
    def add(name,m):
        ii=np.argwhere(m); c=ii[np.argmin(((ii-np.median(ii,axis=0))**2).sum(1))]; y,x=int((c[0]+.5)*H/h),int((c[1]+.5)*W/w)
        if d.dist[y,x]<=0: return
        pts.append(points(d,np.array([y]),np.array([x]))[0]); lab.append(name); val.append([np.mean(dec(R[v][...,0][m])) for v in NAMES])
    for b in (3,4,5,6,7,8,9,10,11,12,13,16):
        m=on&(np.abs(ch-b)<.2)
        if m.sum()>=8: add(f'floor {b:2d}',m)
    for fy in (.12,.2,.28,.36,.42,.46):
        for fx in (.2,.28,.36,.42,.58,.64,.72,.8):
            y,x=int(fy*h),int(fx*w); s=np.s_[y-6:y+6,x-6:x+6]
            if ch[s].min()<7.6 or ch[s].max()>16 or np.ptp(ch[s])>1 or np.ptp(n[s],axis=(0,1)).max()>.15: continue
            m=np.zeros((h,w),bool); m[s]=True; add(f'other x{fx:.2f} y{fy:.2f} ch{np.median(ch[s]):5.1f}',m)
    old=f'{PT}/rows-{sc}.npz'
    if ns=='0': z=np.load(old); assert list(z['lab'])==lab; out={k[1:]:z[k] for k in z.files if k[0]=='o'}
    else: out={k:trace(sc,'irr',pts,'rows'+k,ns,**e).reshape(-1,16) for k,e in (({'':{},'np':{'NOPLANET':'1'}}) if sc=='orbitcabin' else {'':{}}).items()}
    np.savez(f'{PT}/rows-{sc}.npz',lab=np.array(lab),val=np.array(val),**{'o'+k:v for k,v in out.items()})
    for k,o in out.items():
        print(f'\n{sc} {k}\n{"point":26s} traced   +-    1 surf  2 surf inbox% open% | old ref |  191    A-full  A-eye    B    ceiling | ratio to traced: 191 A-full A-eye B ceiling | old/traced')
        for l,v,r in zip(lab,val,o):
            old=np.nan
            if l.startswith('floor'):
                try: i=decode(f'{K}/ref-{sc}-{int(l[5:])}.png'); old=dec(np.median(i[i.shape[0]-28:i.shape[0]-4,100:-100,0]))
                except FileNotFoundError: pass
            print(f'{l:26s} {r[0]:.4f} {r[1]:.4f} {r[2]:.4f} {r[3]:.4f} {100*r[4]/max(r[0],1e-9):4.0f} {100*r[5]:4.0f} | {old:.4f} |',' '.join(f'{x:7.4f}' for x in v),'|',' '.join(f'{x/r[0]:6.2f}' for x in v),f'| {old/r[0]:.2f}   n {r[9:12].round(2)}')
