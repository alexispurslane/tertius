# The read at the border line by line against exact rays, and the lobes that the sweeps make of both.
from c2 import *
M=64
def table():
    f=f'{PT}/cones.npy'
    if not os.path.exists(f):
        g=1.32471795724474602596; i=np.arange(1,400001); z=2*((.5+i/g)%1)-1; a=2*np.pi*((.5+i/g/g)%1); r=np.sqrt(1-z*z); w=np.stack([r*np.cos(a),z,r*np.sin(a)],1); D=np.argmax(w@SRC.T,1); t=np.stack([w[D==d][:M*8] for d in range(32)]); np.save(f,t)
    t=np.load(f)[:,:M]; t.astype(float).tofile(f'{PT}/cones.bin'); return t
CONE=table(); SUN=dict(orbitcabin={'SUNFAR':'1'})
def cones(v):
    O,P=places(v); ids=(O[:,0]+1)+20*((O[:,1]+1)+20*(O[:,2]+1)); D=[];Q=[];I=[]
    for d in range(32): e=np.nonzero(enters(d,O))[0]; D.append(np.full(len(e),d)); Q.append(P[e]); I.append(ids[e])
    return np.concatenate(D),np.concatenate(Q),np.concatenate(I)
def exact(sc,D,Q):
    f=f'{PT}/ex-{sc}.npy'
    if not os.path.exists(f): r=trace(sc,'rad',np.concatenate([np.repeat(Q,M,0),CONE[D].reshape(-1,3)],1),'ex',4,**SUN.get(sc,{})).reshape(-1,5); np.save(f,r.astype(np.float32))
    return np.load(f).reshape(len(D),M,5)
def tstore(sc,v,inset,N=128):
    f=f'{PT}/ts-{sc}-{inset}-{N}.npy'
    if not os.path.exists(f): d,_=rays(N); lo=v.G[2,:3]+inset; e=exitT(np.zeros(3),d,lo,18-2*inset); o=trace(sc,'rad',np.concatenate([d*e[:,None],d],1),'ts',16,**SUN.get(sc,{})).reshape(-1,5); np.save(f,np.stack([o[:,0],np.where(o[:,1]>0,1/np.maximum(np.linalg.norm(o[:,2:],axis=1),1e-9),0)],-1))
    return np.load(f)
def read(S_,N,D,Q,per=2,most=64,reach=1.15,slope=0,hid=0,bis=5,tag='r'):
    S_.astype(float).tofile(f'{PT}/cs-{tag}.bin'); np.concatenate([Q,D[:,None]],1).astype(float).tofile(f'{PT}/ci-{tag}.bin'); subprocess.run([f'{PT}/cread2',f'{PT}/cs-{tag}.bin',str(N),f'{PT}/ci-{tag}.bin',f'{PT}/co-{tag}.bin',str(M),str(per),str(most),str(reach),str(slope),str(hid),str(bis),f'{PT}/cones.bin'],check=True); return np.fromfile(f'{PT}/co-{tag}.bin').reshape(len(D),M)
def toB(D,I,m): B=np.zeros((32,8000)); B[D,I]=m; return B
INR=dict(orbitcabin=((-9.1,-1.65,-9.1),(9.1,5.35,9.1)))
def inside(sc,p): a,b=np.array(INR[sc]); return ((p>a+.02)&(p<b-.02)).all(1)
