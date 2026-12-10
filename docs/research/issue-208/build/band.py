# band.py <scene=base still,new still,stops of both>...: the floor's level (Rec. 709 luma of the finished picture, 0 to 255) by distance across the hand-over, by parts of the picture's width.
# Distance: the largest of the three axis distances from the camera, as the volume's box measures it. Step and edge as in docs/research/issue-197 (band4.py):
# the step is the median level at 7.5 to 8 m minus that at 6 to 6.5 m, the edge the largest change over 0.5 m from 5.5 to 9 m minus the mean change there.
# The wide step is the level at 8 to 8.5 m minus that at 4.5 to 5 m, outside both ends of the fade (5 to 8 m).
# traced: the dump's pixel with its indirect diffuse light replaced by the traced one of all bounces, averaged over each part and distance. dump: the dump's own
# pixel, which checks the replacement's tone curve against the base still (the still has bloom, the dump has none).
from common import *
from PIL import Image
EDGES=np.arange(3.5,10.01,.5); rng=np.random.default_rng(1); NS=int(os.environ.get('NS','1024'))
def tones(x,e): return tone(x,2**e).astype(float)@LUM
for a in sys.argv[1:]:
    sc,r=a.split('='); fb,fn,ev=r.split(','); ev=float(ev); d=Dump(sc); u=np.fromfile(f'{d.D}/cache-023.bin','<u4').reshape(H,W,4); f21=lambda q:(q<<np.uint32(10)).view('<f4').astype(float); x,y=u[...,0],u[...,1]
    dif=np.stack([f21(x&0x1fffff),f21((x>>21)|((y&0x3ff)<<11)),f21((y>>10)&0x1fffff)],-1); ch=np.abs(d.p).max(-1); yy,xx=np.mgrid[0:H,0:W]
    I=[np.asarray(Image.open(f).convert('RGB').resize((W,H),Image.BOX),float)@LUM for f in (fb,fn)]; up={'deck':0}.get(sc,1); fl=(d.dist>0)&(d.n[...,up]>.97)&(d.p[...,up]<-1)
    for lo in (0,.2,.4,.6,.8):
        m0=fl&(xx>=lo*W)&(xx<(lo+.2)*W); M=[m0&(ch>=e)&(ch<e+.5) for e in EDGES]; n=[m.sum() for m in M]
        if min(n[4:11])<60: continue
        rows=np.full((4,len(M)),np.nan)
        for k,m in enumerate(M):
            if n[k]<60: continue
            ys,xs=np.nonzero(m); s=rng.choice(len(ys),min(len(ys),200),False); o=trace(sc,'img',points(d,ys[s],xs[s]),'band',NS,**({'SUNFAR':'1'} if sc=='orbitcabin' else {})).reshape(-1,6)[:,:3].mean(0)
            rows[:,k]=[np.median(I[0][m]),np.median(I[1][m]),np.median(tones(d.hdr[m]-dif[m]+d.base[m]*o,ev)),np.median(tones(d.hdr[m],ev))]
        print(f'{sc} floor, width {lo:.1f} to {lo+.2:.1f}, {ev:+.3f} stops'); print('   from m  ',' '.join('%6.1f'%e for e in EDGES))
        for nm,q in zip(('base','C','traced','dump'),rows):
            g=np.diff(q[4:11]); e=g[np.nanargmax(np.abs(g-np.nanmean(g)))]-np.nanmean(g); print(f'   {nm:8}',' '.join('%6.1f'%v for v in q),f'| step {q[8]-q[5]:+6.1f} | edge {e:+6.1f} | wide step {q[9]-q[2]:+6.1f}',flush=True)
