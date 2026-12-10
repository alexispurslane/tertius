# The walk's frame 30 and the exit cabin: the read at the border against exact rays, and the swept lobes against the swept exact border and the traced light straight from outside.
from bline import *
np.set_printoptions(suppress=True,linewidth=220,precision=4)
ROW=dict(w30=[2078,1754,1430,1106,782],cabin=[3698,4022,4346,4670,4994,5318],orbitcabin=[2078,1754,1430,1105,781])
for sc in sys.argv[1].split(','):
    v=Volc(f'{PT}/dumpc/i1.0/{sc}'); D,Q,I=cones(v); X=exact(sc,D,Q)[...,0]; FX=sweepB(v,toB(D,I,X.mean(1))); c=np.array(ROW[sc]); p=v.points(2)[c]+v.G[2,:3]; t=trace(sc,'lobes',p,'c7',2000000,**SUN.get(sc,{})).reshape(-1,6,13); T1=t[:,:,6:8].sum(2)
    o=Vol(sc); of=np.array([(o.fieldAt(2,np.array([k]))[0][:,3:4]*(o.border[:,:6,:3]@LUM)).sum(0) for k in c])
    print(sc,'place (m)',p[:,[1]].T.round(1),np.abs(p).max(1).round(1)); print('  traced, straight from outside, up lobe         ',T1[:,2],' mean of six lobes',T1.mean(1)); print('  base, T_d x the eye\'s far lobes                ',of[:,2],of.mean(1)); l=lobes(FX[2],CW)[c]; print('  C with the exact border, plain weights         ',l[:,2],l.mean(1))
    dx=lobes(FX[2],CW)
    for inset in (1.,2.):
        S_=tstore(sc,v,inset)
        for per,most,sl,hid in ((2,64,0,0),(1,128,3,0),(1,128,3,1),(2,64,3,1)):
            r=read(S_,128,D,Q,per=per,most=most,slope=sl,hid=hid); F=sweepB(v,toB(D,I,r.mean(1))); l=lobes(F[2],CW); bad=((r>2*X+.05)).mean(); lost=(r<.5*X-.05).mean(); print(f'  C inset {inset} step {per} slope {sl} {"black  " if hid else "goes on"} up           ',l[c][:,2],l[c].mean(1),f'| all cells over exact {l.mean()/dx.mean():.2f}, lines too bright {bad:.4f}, too dark {lost:.4f}')
