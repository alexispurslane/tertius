import numpy as np,sys
D=sys.argv[1]; F=23
rd=lambda n,c,t=np.float32:np.fromfile(f'{D}/{n}-{F:03d}.bin',t).reshape(-1,c)
L=rd('lights',32); Lu=L.view(np.uint32)
print(D.rsplit('/',1)[1],'lights',len(L))
for i,l in enumerate(L): print(i,'pos',l[:3].round(2),'reach %.4g'%l[3],'I',l[4:7].round(3),'kind',l[7],'dir',l[8:12].round(3),'in,rad',l[12:14],'hh',l[16:19].round(3),'shadow',Lu[i,20:24],'map',Lu[i,27],'main',Lu[i,28])
sc=rd('scene',27); inst=rd('instances',13); print('tris',len(sc),'nonfinite',(~np.isfinite(sc).all(1)).sum(),'inst',len(inst))
cnt=np.bincount(sc[:,24].astype(int),minlength=len(inst))
for i,q in enumerate(inst):
    if q[3]>30 or q[11]: print(i,'pos',q[:3].round(1),'rad %.4g'%q[3],'mesh/mat/flags/alpha',q[4:8].astype(int),'holds',q[11],'map',q[12],'tris',cnt[i])
print('glass',np.where(inst[:,7]==1)[0].tolist()); print('flags',np.unique(inst[:,6],return_counts=True))
m=rd('materials',16)
for a in range(len(m)):
    if m[a,4:7].max()>0: print('emissive mat',a,m[a,4:7],'inst',np.where(inst[:,5]==a)[0].tolist()[:12],'holds',inst[inst[:,5]==a][:12,11])
k=np.fromfile(f'{D}/constants-{F:03d}.bin',np.float32); i=np.where(k==6371000)[0]; print('radius idx',i)
