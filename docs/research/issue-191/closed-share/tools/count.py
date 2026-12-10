# count.py <dump base> <dump new>: separated taps whose fill multiplies the light by more than 5 and adds more than 0.5
from prep import *
import prep
import inspect
def count(v,rule,f):
    n={0:0,1:0,2:0}; tot=0
    for L in range(3):
        s=SIDE[L]; N=s**3; c=allcells(L); g=FIRST[L]+np.arange(N)
        for d in range(32):
            st=STEP[d]; pd=st/abs(st).max(); T=[tapw(st,i) for i in range(4)]; T=[(w,o) for w,o in T if w>0]
            ap=np.where(v.kept&(v.an[...,3]>0),np.maximum(v.an[...,:3]@pd/4096,0),0); wv=sum(w*((v.vis>>np.uint32(tvi(-o)))&1) for w,o in T)
            rate=np.where(wv>1e-6,np.minimum(1,ap/np.maximum(wv,1e-6)),0)
            for w,o in T:
                S=c+o; ok=((S>=0)&(S<s)).all(1); Sc=np.clip(S,0,s-1); sg=FIRST[L]+Sc[:,0]+s*(Sc[:,1]+s*Sc[:,2]); t=v.taps[tvi(-o)][g]
                ok&=((t[:,0]&0xffff)==0)&((t[:,1]>>8)&1==1); vs=(t[:,0]>>16)&63; E=np.zeros((N,3)); A=np.zeros(N)
                for k in range(6): r=np.where((vs>>k)&1==1,rate[sg,k],0); A+=r; E+=r[:,None]*v.bounce[sg,k,:3]
                ok&=(A>0)&(A<1); M=E/np.maximum(A,1e-9)[:,None]; hE=0*E; hA=0*A; hs=(t[:,1]>>9)&63
                if rule=='new':
                    for k in range(6): a=np.where((hs>>k)&1==1,np.minimum(1,ap[sg,k]),0); hA+=a; hE+=a[:,None]*np.minimum(v.bounce[sg,k,:3],M)
                kp=np.where(hA>0,np.minimum(1,(1-A)/np.maximum(hA,1e-9)),0); F=(E+kp[:,None]*hE)/np.maximum(A+kp*hA,1e-9)[:,None]
                add=w*((F-E)@LUM); sc=(F@LUM)/np.maximum(E@LUM,1e-12); m=ok&(add>.5)&(sc>5); n[L]+=int(m.sum()); tot+=add[m].sum()
                if rule=='new' and f==18 and L==2 and d==15:
                    i=10+18*(9+18*3); print('   the fault tap: seen cover',A[i].round(3),'light before',(E[i]@LUM).round(3),'after',(F[i]@LUM).round(3)) if o.tolist()==[1,1,-1] else None
    return n,sum(n.values()),round(float(tot))
for f in (16,17,18,19,20,72,74,76,78): print(f,'88e5ef48d',count(V(f,sys.argv[1]),'old',f),'new',count(V(f,sys.argv[2]),'new',f))
