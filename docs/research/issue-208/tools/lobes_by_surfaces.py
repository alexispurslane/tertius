# The floor row's cells, the up lobe, exact cosines: engine near and far against traced near and far by number of surfaces and by source.
from vol import *
sc=sys.argv[1]; ns=int(sys.argv[2]); env={'SUNFAR':'1'} if sc=='orbitcabin' else {}; v=Vol(sc); L=2
cells=np.array(dict(orbitcabin=[2078,1754,1430,1105,781],w30=[2078,1754,1430,1106,782],cabin=[3698,4022,4346,4670,4994,5318])[sc]); P3=v.point(L,cells)
t=trace(sc,'lobes',P3,'a6',ns,**env).reshape(-1,6,13)[:,2]; f=v.fieldAt(L,cells); lobe=v.filtered[FIRST[L]+cells,2,:3]@LUM; far=(f[...,3]*(v.border[:,2,:3]@LUM)).sum(1); near=lobe-far
w=np.maximum(SRC[:,1],0)*W_; w/=w.sum(); T_=(w*f[...,3]).sum(1)
print(sc,'up lobe, E/pi | near: engine, traced 1 | 2 | 3+ surfaces | far: engine, traced 1 | 2 | 3+ | sun part of traced near2, far2 | open share engine, traced')
for i in range(len(cells)):
    n=[t[i,2*k]+t[i,2*k+1] for k in range(3)]; o=[t[i,6+2*k]+t[i,7+2*k] for k in range(3)]
    print(f'dist {np.abs(P3[i]).max():.1f} | {near[i]:.5f} , {n[0]:.5f} {n[1]:.5f} {n[2]:.5f} | {far[i]:.5f} , {o[0]:.5f} {o[1]:.5f} {o[2]:.5f} | {(t[i,1]+t[i,3])/(n[0]+n[1]):.2f} {(t[i,7]+t[i,9])/(o[0]+o[1]):.2f} | {T_[i]:.3f} {t[i,12]:.3f} || engine/2surf near {near[i]/(n[0]+n[1]):.2f} far {far[i]/(o[0]+o[1]):.2f} all/all {lobe[i]/(sum(n)+sum(o)):.2f}')
q=trace(sc,'hit',np.concatenate([np.zeros((20000,3)),np.random.default_rng(1).normal(size=(20000,3))],1),'a6h',1).reshape(-1,7); r=np.linalg.norm(q[:,1:4],axis=1); print('from the eye: share of rays that hit within 0.3 m',((q[:,0]>0)&(r<.3)).mean())
