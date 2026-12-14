import numpy as np, os
S=os.environ['S']; z=np.load(f'{S}/cells-ceiling.npz')
eng,tr,cosv,hit_t,t,o,d=[z[k] for k in 'eng tr cosv hit_t t o d'.split()]
far=np.linalg.norm(t[...,2:5]-o,axis=-1)>1e4
m=(cosv>0)&(t[...,1]>0)&far
pi,ci=np.nonzero(m)
for p,c in zip(pi,ci):
    print(p,c,'eng %.2f tr %.2f ratio %.3f t_eng %.0f t_tr %.0f cos %.3f dir %s'%(eng[p,c],tr[p,c],eng[p,c]/tr[p,c],hit_t[p,c],np.linalg.norm(t[p,c,2:5]-o[p,0]),cosv[p,c],np.round(d[p,c],3)))
