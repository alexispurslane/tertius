# The planes of the 1 m grid, stage by stage, against the tracer at each plane's place: the radiance from direct light (planeSent / area) and the
# radiance that the bounce pass adds (bounce - planeSent / area), which is the gathered light of one surface times the paint.
from vol import *
sc=sys.argv[1]; env={'SUNFAR':'1'} if sc=='orbitcabin' else {}; v=Vol(sc); L=2; n=18; rng=np.random.default_rng(5); K0=FIRST[L]*6; N=5832*6
su=v.surf[K0:K0+N]; an=su[:,0]; area=an[:,3]; nm=an[:,:3]/np.maximum(np.linalg.norm(an[:,:3],axis=1),1e-9)[:,None]; k=np.arange(N); c=k//6; cc=np.stack([c%n,c//n%n,c//n//n],-1); pl=(cc+su[:,1,:3])*v.grids[L,3]+v.grids[L,:3]
ok=(area>2500)&(np.linalg.norm(an[:,:3],axis=1)>.98*area)&(np.abs(nm).max(1)>.98); idx=rng.permutation(np.nonzero(ok)[0])[:3000]; p=pl[idx]; m=nm[idx]
h=trace(sc,'hit',np.concatenate([p+.2*m,-m],1),'b1h',1,**env).reshape(-1,7); d=np.linalg.norm(h[:,1:4]-(p+.2*m),axis=1); good=(h[:,0]>0)&(abs(d-.2)<.03)&((h[:,4:7]*m).sum(1)>.98); idx,p,m=idx[good],p[good],m[good]
q=p*np.array([.8,0,.8])+np.array([0,-.3,0]); r=q-(p+.02*m); dd=np.linalg.norm(r,axis=1); h=trace(sc,"hit",np.concatenate([p+.02*m,r/dd[:,None]],1),"b1v",1,**env).reshape(-1,7); room=((r*m).sum(1)>0)&((h[:,0]==0)|(np.linalg.norm(h[:,1:4]-(p+.02*m),axis=1)>dd)); idx,p,m=idx[room],p[room],m[room]
e0=(v.sent[K0+idx,:3]/area[idx,None])@LUM; e1=v.bounce[K0+idx,:3]@LUM-e0
t0=trace(sc,'rad',np.concatenate([p+.2*m,-m],1),'b1r',64,**env).reshape(-1,5)[:,0]; im=trace(sc,'split',np.concatenate([p+.01*m,m],1),'b1s',20000,**env).reshape(-1,5); g=im[:,0]+im[:,1]
w=trace(sc,'img',np.concatenate([p+.2*m,-m],1),'b1i',16,**env).reshape(-1,6)[:,3:]@LUM; al=np.where(w>1e-7,t0/np.maximum(w,1e-12),np.nan)
print(sc,len(idx),'planes | sum over planes: direct radiance engine, traced, ratio | gathered one-surface light x paint: engine, traced')
for name,s in (('floor (up)',m[:,1]>.9),('ceiling (down)',m[:,1]<-.9),('walls',abs(m[:,1])<.5),('all',m[:,1]>-2)):
    a=np.nanmedian(al[s]); t1=g[s]*np.where(np.isnan(al[s]),a,al[s]); tt1=t1.sum(); print(f'{name:15} n {s.sum():5} | {e0[s].mean():.5f} {t0[s].mean():.5f} {e0[s].sum()/t0[s].sum():.2f} | {e1[s].mean():.6f} {t1.mean():.6f} {e1[s].sum()/tt1:.2f} | paint {a:.2f} | median ratio of the gather {np.median(e1[s]/np.maximum(t1,1e-9)):.2f}')
