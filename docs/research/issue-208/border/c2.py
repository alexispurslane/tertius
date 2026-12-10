# Design C: the far store read from the grid's face, swept inward. All six lobes of every cell inside the room.
from sweepc import *
import sys,itertools
def store(dir):
    F=np.stack([np.fromfile(f'{dir}/far{k}-023.bin','<f2').reshape(-1,4) for k in range(6)]).reshape(-1,4).astype(float); return F[:,:3]@LUM,F[:,3],int(round((len(F)/6)**.5))
def cread(L,inv,N,q,lines=64,per=2,most=64,reach=1.15,tag='x'):
    np.stack([L,inv],-1).tofile(f'{PT}/cs-{tag}.bin'); np.asarray(q,float).tofile(f'{PT}/ci-{tag}.bin'); subprocess.run([f'{PT}/cread',f'{PT}/cs-{tag}.bin',str(N),f'{PT}/ci-{tag}.bin',f'{PT}/co-{tag}.bin',str(lines),str(per),str(most),str(reach)],check=True); return np.fromfile(f'{PT}/co-{tag}.bin')
def places(v): # every outside cell of the outer grid that a tap can reach, and its place on the face: the border cell's field point moved onto the face
    r=np.arange(-1,19); O=np.array([o for o in itertools.product(r,r,r) if min(o)<0 or max(o)>17]); cc=np.clip(O,0,17); p=v.points(2)[cc[:,0]+18*(cc[:,1]+18*cc[:,2])].copy(); p=np.where(O<0,0.,np.where(O>17,18.,p)); return O,p+v.G[2,:3]
ST=steps()
def enters(d,O): # the light travels along step d, so it enters through the faces on the source's side
    s=np.sign(ST[d]); return (((O<0)&(s>0))|((O>17)&(s<0))).any(1)&~((((O<0)&(s<0))|((O>17)&(s>0))).any(1))
def border(v,dir,**k):
    L,inv,N=store(dir); O,P=places(v); B=np.zeros((32,20**3)); ids=(O[:,0]+1)+20*((O[:,1]+1)+20*(O[:,2]+1)); Q=[];at=[]
    for d in range(32): e=enters(d,O); Q.append(np.concatenate([P[e],np.full((e.sum(),1),d)],1)); at.append((d,ids[e]))
    r=cread(L,inv,N,np.concatenate(Q),**k); j=0
    for d,i in at: B[d,i]=r[j:j+len(i)]; j+=len(i)
    return B,j
def sweepB(v,B): v.k=1; return v.sweep(lambda d,o:B[d][(o[:,0]+1)+20*((o[:,1]+1)+20*(o[:,2]+1))][:,None])
AX=np.array([(1,0,0),(-1,0,0),(0,1,0),(0,-1,0),(0,0,1),(0,0,-1)],float); CW=np.maximum(SRC@AX.T,0)*W_[:,None]; CW/=CW.sum(0)
def eyeShape(L,N): # F[d][side] over the mean light of cone d, at the eye
    w,om=rays(N); D=np.argmax(w@SRC.T,1); F=np.stack([np.bincount(D,L*om*np.maximum(w@a,0)/np.pi,32) for a in AX],1); m=np.bincount(D,L*om,32)/np.bincount(D,om,32); U=np.stack([np.bincount(D,om*np.maximum(w@a,0)/np.pi,32) for a in AX],1); return np.where(m[:,None]>1e-9,F/np.maximum(m,1e-9)[:,None],U),F,U
def lobes(F,K): return np.einsum('dck,ds->cs',F,K)
ROOM=dict(hall30=((-15,-2,-15),(15,2,15)),hall40=((-20,-2,-20),(20,2,20)),hall17=((-8.3,-2,-8.3),(8.3,2,8.3)),orbitcabin=None)
if __name__=='__main__':
    np.set_printoptions(suppress=True,linewidth=200,precision=4)
    for sc in sys.argv[1].split(','):
        for inset in sys.argv[2].split(','):
            dir=f'{PT}/dumpc/i{inset}/{sc}'; v=Volc(dir); room=ROOM[sc]
            if room is None:
                d=Dump_=None; room=((-9.1,-1.65,-9.1),(9.1,5.7,9.1))
            for per,most,reach in ((2,64,1.15),(.5,256,1.15),(.125,1024,1.15)):
                B,n=border(v,dir,per=per,most=most,reach=reach,tag=sc+inset); F=sweepB(v,B); print(f'{sc} inset {inset} step {per}: {n} cones; border max {B.max():.2f}')
                for L in range(3):
                    p=v.points(L)*v.G[L,3]+v.G[L,:3]; h=0.02; ins=((p>np.array(room[0])+h)&(p<np.array(room[1])-h)).all(1); l=lobes(F[L],CW)[ins]; print(f'   level {L} cells {ins.sum()}: mean by lobe',l.mean(0),' most',l.max(0),' whole GPU (failed build) mean',v.filt[FIRST[L]:FIRST[L]+SIDE[L]**3,:6][ins].mean(0).round(3))
                O,P=places(v); inb=((P>np.array(room[0])+.02)&(P<np.array(room[1])-.02)).all(1); ids=(O[:,0]+1)+20*((O[:,1]+1)+20*(O[:,2]+1)); dn=SRC[:,1]<0; X=B[:,ids[inb]]; print('   border places in the room',inb.sum(),'mean down',X[dn].mean().round(5),'up',X[~dn].mean().round(5),'most',X.max().round(3),'share of cones above 0.01',(X>.01).mean().round(5))
