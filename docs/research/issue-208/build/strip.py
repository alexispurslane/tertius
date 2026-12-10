# strip.py: the far store's rule for the surfaces inside the volume's box. "inset m": it keeps those outside the box less m meters on every side. "strip s": it also keeps a surface further in where
# h (1/r - 1/f) is at most s rad (pt.cpp, far). "black": a kept surface inside the box gives a line that ends on it no light.
# The far lobes of cells near the eye (within 4 m) and farther out (4 to 8 m) against the traced light straight from outside: the sum of the errors over the sum of the light, and the mean over the traced mean.
from bline import *
np.set_printoptions(suppress=True,linewidth=220,precision=3)
def read3(S_,N,D,Q,tag): S_.astype(float).tofile(f'{PT}/cs-{tag}.bin'); np.concatenate([Q,D[:,None]],1).astype(float).tofile(f'{PT}/ci-{tag}.bin'); subprocess.run([f'{PT}/cread3',f'{PT}/cs-{tag}.bin',str(N),f'{PT}/ci-{tag}.bin',f'{PT}/co-{tag}.bin',str(M),'2','999','1e9','0','0','5',f'{PT}/cones.bin'],check=True,env={**os.environ,'ST0':'1'}); return np.fromfile(f'{PT}/co-{tag}.bin').reshape(len(D),M)
def fstore(sc,inset,strip):
    f=f'{PT}/tf-{sc}-{inset}-{strip}.npy'; w,_=rays(128)
    if not os.path.exists(f): o=trace(sc,'far',np.concatenate([w*0,w],1),'tf',16,INSET=str(inset),STRIP=str(strip),**SUN.get(sc,{})).reshape(-1,5); np.save(f,np.stack([o[:,0],np.where(o[:,1]>0,1/np.maximum(np.linalg.norm(o[:,2:],axis=1),1e-9),0)],-1))
    return np.load(f)
ROW=dict(w30=[2078,1754,1430,1106,782],cabin=[3698,4022,4346,4670,4994,5318]); RULES=eval(os.environ.get('RULES','((5,-1,0),(2,-1,0),(2,-1,1),(2,.035,0),(2,.035,1),(1,.035,0),(1,.035,1),(1,.05,1),(0,.035,1))'))
for sc in ('deck','handoff540','cabin','w30','orbitcabin'):
    v=Volc(f'{PT}/dumpc/i2.0/{sc}'); D,Q,I=cones(v); lo=v.G[2,:3]; p=v.points(2)+lo; w,om=rays(128); Dn=np.argmax(w@SRC.T,1); z=None
    if sc!='orbitcabin': z=np.load(f'{PT}/k-{sc}.npz'); c,nn,t=z['c'],int(z['n']),z['t']; e=lambda a,s:abs(a[s]-t[s]).sum()/t[s].sum(); m=lambda a,s:a[s].sum()/t[s].sum()
    for inset,strip,black in RULES:
        S_=fstore(sc,inset,strip).copy(); x=w/np.maximum(S_[:,1:],1e-9); ins=(S_[:,1]>0)&((x>=lo)&(x<lo+18)).all(1)
        if black: S_[ins,0]=0
        K,F,U=eyeShape(S_[:,0],128); Mn=np.bincount(Dn,S_[:,0]*om,32)/np.bincount(Dn,om,32); G=sweepB(v,toB(D,I,read3(S_,128,D,Q,'str').mean(1)))[2]; l=lobes(G,np.where(Mn[:,None]>1e-9,F/np.maximum(Mn,1e-9)[:,None],U))
        s=f'{sc:10} inset {inset} strip {strip:5} {"black" if black else "lit  "} kept inside the box {ins.mean():.3f} | '
        if z is not None: s+=f'near: error {e(l[c],slice(0,nn)):.3f} mean {m(l[c],slice(0,nn)):.2f} | far: error {e(l[c],slice(nn,None)):.3f} mean {m(l[c],slice(nn,None)):.2f}'
        else: k=inside(sc,p); s+=f'inside the cabin: mean {l[k].mean():.5f} most {l[k].max():.4f}'
        if sc in ROW: s+=f' | up lobe of the row {l[ROW[sc],2]}'
        print(s,flush=True)
