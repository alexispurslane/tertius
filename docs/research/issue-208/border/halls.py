# The reach (how many times as near a surface can be and still stop a line) against leaks in the halls and light in the open scenes. GPU far stores.
from bline import *
np.set_printoptions(suppress=True,linewidth=220,precision=3); yaw=np.deg2rad(30)
T1=dict(w30=np.array([.2099,.3659,.3526,.4368,.5654]),cabin=np.array([1.6613,1.1917,.48,.2462,.0854,.1068])); ROW=dict(w30=[2078,1754,1430,1106,782],cabin=[3698,4022,4346,4670,4994,5318])
sets=[(per,most,rch,sl,hid) for per,most in ((1,128),(2,64)) for rch,sl,hid in ((1.15,3,0),(1.3,3,0),(1.5,3,0),(2,3,0),(3,3,0),(1e9,0,0),(1.15,3,1))]
R={}
for inset in ('1.0','2.0'):
    for sc in ('hall30','hall40','hall30turned','orbitcabin','w30','cabin'):
        dr=f'{PT}/dumpc/i{inset}/{sc}'; v=Volc(dr); D,Q,I=cones(v); L_,inv,N=store(dr); S_=np.stack([L_,inv],-1)
        if sc.startswith('hall'):
            h=15 if '30' in sc else 20; rot=yaw if 'turned' in sc else 0; M_=np.array([[np.cos(rot),0,-np.sin(rot)],[0,1,0],[np.sin(rot),0,np.cos(rot)]]); ins=lambda p:(abs((p@M_.T)[:,1])<1.98)&(abs((p@M_.T)[:,[0,2]])<h-.02).all(1)
        elif sc=='orbitcabin': ins=lambda p:inside(sc,p); X=exact(sc,D,Q)[...,0]; k=ins(Q); LX=lobes(sweepB(v,toB(D,I,X.mean(1)))[2],CW)
        lv=ins(v.points(2)+v.G[2,:3]) if sc not in ROW else None
        for s in sets:
            per,most,rch,sl,hid=s; r=read(S_,N,D,Q,per=per,most=most,reach=rch,slope=sl,hid=hid); l=lobes(sweepB(v,toB(D,I,r.mean(1)))[2],CW)
            if sc.startswith('hall'): R[inset,sc,s]=f'{l[lv].mean():.5f}/{l[lv].max():.3f}'
            elif sc=='orbitcabin': R[inset,sc,s]=f'{l[lv].mean()/LX[lv].mean():.2f}/{(l[lv]-LX[lv]).max():.2f}'
            else: R[inset,sc,s]=' '.join(f'{x:.2f}' for x in l[ROW[sc]][:,2]/T1[sc])
print('halls: mean/most far lobe in the 1 m cells inside (truth 0). orbit: mean over exact border/largest excess. walk and exit cabin: up lobe over traced light straight from outside, along the row')
for inset in ('1.0','2.0'):
    for s in sets: print(f'inset {inset} step {s[0]} reach {s[2]:g} slope {s[3]} {"black" if s[4] else ""}: '+' | '.join(f'{sc} {R[inset,sc,s]}' for sc in ('hall30','hall40','hall30turned','orbitcabin','w30','cabin')))
