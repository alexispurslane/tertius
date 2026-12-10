# black.py: what the surfaces between the far box and the volume's box give to a line that ends on them: their own light, or none (black), for a far box 2 and 5 m inside the volume's box.
# The far lobes of cells near the eye (within 4 m) and farther out (4 to 8 m) against the traced light straight from outside: the sum of the errors over the sum of the light, and the mean over the traced mean.
from bline import *
np.set_printoptions(suppress=True,linewidth=220,precision=2); rng=np.random.default_rng(4)
def read3(S_,N,D,Q,tag): S_.astype(float).tofile(f'{PT}/cs-{tag}.bin'); np.concatenate([Q,D[:,None]],1).astype(float).tofile(f'{PT}/ci-{tag}.bin'); subprocess.run([f'{PT}/cread3',f'{PT}/cs-{tag}.bin',str(N),f'{PT}/ci-{tag}.bin',f'{PT}/co-{tag}.bin',str(M),'2','999','1e9','0','0','5',f'{PT}/cones.bin'],check=True,env={**os.environ,'ST0':'1'}); return np.fromfile(f'{PT}/co-{tag}.bin').reshape(len(D),M)
ROW=dict(w30=[2078,1754,1430,1106,782],cabin=[3698,4022,4346,4670,4994,5318])
for sc in ('deck','handoff540','cabin','w30','orbitcabin'):
    v=Volc(f'{PT}/dumpc/i2.0/{sc}'); D,Q,I=cones(v); lo=v.G[2,:3]; p=v.points(2)+lo; T=v.field[DIR*FIRST[2]:,3].reshape(32,-1); w,om=rays(128); Dn=np.argmax(w@SRC.T,1); t=None
    if sc!='orbitcabin': # the same cells as error.py
        ok=T.mean(0)>.1; near=np.nonzero((abs(p)<4).all(1)&ok)[0]; far=np.nonzero((abs(p).max(1)>4)&(abs(p)<8).all(1)&ok)[0]; rr=np.random.default_rng(4); 
        f=f'{PT}/k-{sc}.npz'
        if not os.path.exists(f): c=np.concatenate([rng.choice(near,min(200,len(near)),False),rng.choice(far,min(300,len(far)),False)]); np.savez(f,c=c,n=min(200,len(near)),t=trace(sc,'lobes',p[c],'blk',100000).reshape(-1,6,13)[:,:,6:8].sum(2))
        z=np.load(f); c,nn,t=z['c'],int(z['n']),z['t']; e=lambda a,s:abs(a[s]-t[s]).sum()/t[s].sum(); m=lambda a,s:a[s].sum()/t[s].sum()
    for inset,black in ((2.,0),(2.,1),(5.,0),(5.,1)):
        S_=tstore(sc,v,inset).copy(); x=w/np.maximum(S_[:,1:],1e-9); ins=(S_[:,1]>0)&((x>=lo)&(x<lo+18)).all(1)
        if black: S_[ins,0]=0
        K,F,U=eyeShape(S_[:,0],128); Mn=np.bincount(Dn,S_[:,0]*om,32)/np.bincount(Dn,om,32); G=sweepB(v,toB(D,I,read3(S_,128,D,Q,'blk').mean(1)))[2]; l=lobes(G,np.where(Mn[:,None]>1e-9,F/np.maximum(Mn,1e-9)[:,None],U))
        s=f'{sc} far box {inset:.0f} m inside, {"black " if black else "lit   "} texels inside the box {ins.mean():.3f} | '
        if t is not None: s+=f'near: error {e(l[c],slice(0,nn)):.3f} mean {m(l[c],slice(0,nn)):.2f} | far: error {e(l[c],slice(nn,None)):.3f} mean {m(l[c],slice(nn,None)):.2f}'
        else: k=inside(sc,p); s+=f'inside the cabin: mean {l[k].mean():.5f} most {l[k].max():.4f}'
        if sc in ROW: s+=f' | up lobe of the row {l[ROW[sc],2]}'
        print(s,flush=True)
