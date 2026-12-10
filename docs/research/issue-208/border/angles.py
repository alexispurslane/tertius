# The angles: far lobes of C with plain cone weights (CW) and with the eye's shape inside each cone, against the store's exact cosine sums.
from bline import *
np.set_printoptions(suppress=True,linewidth=220,precision=3)
def shape(S_,N): return eyeShape(S_[:,0],N)
CFG=dict(per=2,most=64,reach=1e9,slope=0)
print('1. At the eye itself in open space: each lobe over the exact cosine mean (+x -x up down +z -z)')
def lay(f,N=128): d,_=rays(N); el=np.degrees(np.arcsin(d[:,1])); az=np.degrees(np.arctan2(d[:,0],d[:,2])); return f(el,az,d).astype(float)
L0={'uniform':lay(lambda e,a,d:0*e+1),'ring -4..12':lay(lambda e,a,d:(e>-4)&(e<12)),'low band 2..9.7':lay(lambda e,a,d:(e>2)&(e<9.7)),'high band 10..30':lay(lambda e,a,d:(e>10)&(e<30)),'panel at 45':lay(lambda e,a,d:(abs(e-45)<12)&(abs(a)<17)),'half sky':lay(lambda e,a,d:e>0)}
for sc in ('deck','handoff540'): L0[sc]=store(f'{PT}/dumpc/i2.0/{sc}')[0]
for n,L in L0.items():
    K,F,U=eyeShape(L,128); E=F.sum(0); w,om=rays(128); D=np.argmax(w@SRC.T,1); m=np.bincount(D,L*om,32)/np.bincount(D,om,32); p=m@CW; g=E>.02*E.max(); print(f'   {n:18s} plain',np.where(g,p/np.maximum(E,1e-12),np.nan),' shape',np.where(g,(m@K)/np.maximum(E,1e-12),np.nan))
print('2. The deck and the hand-off: far lobes of the 1 m cells near the eye, C over today (T_d x the eye\'s lobes of the same store)')
for sc in ('deck','handoff540'):
    dr=f'{PT}/dumpc/i2.0/{sc}'; v=Volc(dr); D,Q,I=cones(v); L_,inv,N=store(dr); S_=np.stack([L_,inv],-1); K,F,U=eyeShape(L_,N); r=read(S_,N,D,Q,**CFG); G=sweepB(v,toB(D,I,r.mean(1))); T=v.field[DIR*FIRST[2]:,3].reshape(32,-1)
    p=v.points(2)+v.G[2,:3]; near=(abs(p)<5).all(1)&(T.mean(0)>.2); now=np.einsum('dc,ds->cs',T,F); a=lobes(G[2],CW); b=lobes(G[2],K); print(f'   {sc}: {near.sum()} open cells within 5 m. today mean',now[near].mean(0)); print('      plain / today',a[near].mean(0)/now[near].mean(0)); print('      shape / today',b[near].mean(0)/now[near].mean(0))
print('3. The shape factor in the closed and the traced scenes: mean/most far lobe, then the up lobe over traced')
T1=dict(w30=np.array([.2099,.3659,.3526,.4368,.5654]),cabin=np.array([1.6613,1.1917,.48,.2462,.0854,.1068])); ROW=dict(w30=[2078,1754,1430,1106,782],cabin=[3698,4022,4346,4670,4994,5318])
for sc in ('hall30','hall40','hall30turned','orbitcabin','w30','cabin'):
    dr=f'{PT}/dumpc/i2.0/{sc}'; v=Volc(dr); D,Q,I=cones(v); L_,inv,N=store(dr); S_=np.stack([L_,inv],-1); K,F,U=eyeShape(L_,N); r=read(S_,N,D,Q,**CFG); G=sweepB(v,toB(D,I,r.mean(1))); a=lobes(G[2],CW); b=lobes(G[2],K)
    if sc in ROW: print(f'   {sc} plain',a[ROW[sc]][:,2]/T1[sc],'shape',b[ROW[sc]][:,2]/T1[sc])
    else:
        h=dict(hall30=15,hall40=20,hall30turned=15).get(sc); rot=np.deg2rad(30) if 'turned' in sc else 0; M_=np.array([[np.cos(rot),0,-np.sin(rot)],[0,1,0],[np.sin(rot),0,np.cos(rot)]]); q=(p0:=v.points(2)+v.G[2,:3])@M_.T; k=inside(sc,p0) if h is None else (abs(q[:,1])<1.98)&(abs(q[:,[0,2]])<h-.02).all(1); T=v.field[DIR*FIRST[2]:,3].reshape(32,-1); print(f'   {sc} plain {a[k].mean():.5f}/{a[k].max():.4f} shape {b[k].mean():.5f}/{b[k].max():.4f}; largest shape factor over plain {(K/np.maximum(U,1e-9)).max():.1f}')
