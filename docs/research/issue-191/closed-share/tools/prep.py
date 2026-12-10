# The sweep preparation (volume_prep.comp) on the CPU, from a volume dump. rule 'old' is 88e5ef48d's fill.
#   'clamp': every plane of the source cell that faces the direction counts, with min(its light, the seen mean).
#   'open':  the same, but only the planes that the open space around the tap's cell sees.
import sys, os; sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from lib import *
def allcells(L): n=SIDE[L]; g=np.arange(n**3); return np.stack([g%n,g//n%n,g//n//n],-1)
VEC=np.array([[s%3-1,s//3%3-1,s//9-1] for s in range(27)])
def openmask(v,L,vec):
    # bits relative to S = c + vec of the cells N whose tap from c passes, and c itself
    n=SIDE[L]; c=allcells(L); g=FIRST[L]+np.arange(n**3); m=np.zeros(n**3,np.uint32)
    for a in VEC:
        r=a-vec
        if abs(r).max()>1: continue
        N=c+a; ok=((N>=0)&(N<n)).all(1)
        p=np.ones(n**3,bool) if not a.any() else (v.taps[tvi(-a)][g,0]&0xffff)>=32768
        m|=np.where(ok&p,np.uint32(1<<int(tvi(r))),0).astype(np.uint32)
    return m
def run(v,rule='old',levels=(0,1,2),stats=None):
    out={}
    for L in levels:
        n=SIDE[L]; N=n**3; c=allcells(L); g=FIRST[L]+np.arange(N); G=v.grids[L]
        ctr=G[:3]+(c+.5)*G[3]; share=np.ones(N) if L==2 else np.clip(n/2-.5*0-abs(ctr/G[3]).max(1)-0.0,0,1)
        selft=v.taps[13][g]; om={}
        for d in range(32):
            st=STEP[d]; pd=st/abs(st).max(); P=v.prep[32*FIRST[L]+d*N:32*FIRST[L]+(d+1)*N]
            flag=(P[:,1]>>31)==1
            rad0=np.clip(v.sent[...,:3]/np.maximum(v.an[...,3:],1),0,65504); rad1=v.bounce[...,:3]
            ap=np.where(v.kept&(v.an[...,3]>0),np.maximum(v.an[...,:3]@pd/4096,0),0)
            T=[tapw(st,i) for i in range(4)]; T=[(w,o) for w,o in T if w>0]
            wv=sum(w*((v.vis>>np.uint32(tvi(-o)))&1) for w,o in T)
            rate=np.where(wv>1e-6,np.minimum(1,ap/np.maximum(wv,1e-6)),0); closer=np.where(wv>1e-6,rate,np.minimum(1,ap))
            def R(cell,slot): return np.where(flag[:,None],rad1[cell,slot],rad0[cell,slot])
            def lookup(code,ref,lev):   # hit plane's global cell and slot
                q=ref+VEC[np.minimum(code//6,26)]; m=SIDE[lev]; ok=(code<162)&((q>=0)&(q<m)).all(1); q=np.clip(q,0,m-1); return FIRST[lev]+q[:,0]+m*(q[:,1]+m*q[:,2]),code%6,ok
            def hidden(cell,ok,seenbits,mask,E,A,closed):
                if rule=='old': hE=0*E; hA=0*A
                else:
                    M=E/np.maximum(A,1e-12)[:,None]; hE=0*E; hA=0*A
                    for k in range(6):
                        use=ok&((seenbits>>k)&1==0)&(ap[cell,k]>0)
                        if rule=='open': use&=(v.vis[cell,k]&mask)!=0
                        a=np.where(use,ap[cell,k],0); hA=hA+a; hE=hE+a[:,None]*np.minimum(R(cell,k),M)
                f=(A>0)&(A<closed); w=np.where(hA>0,np.minimum(1,(closed-A)/np.maximum(hA,1e-12)),0)
                E2=E+w[:,None]*hE; A2=A+w*hA; s=np.where(f,closed/np.maximum(A2,1e-12),1)
                return np.where(f[:,None],E2*s[:,None],E),np.where(f,closed,A)
            sumE=np.zeros((N,3)); pt=np.zeros(N); orph=np.zeros(N)
            for w,o in T:
                S=c+o; ing=((S>=0)&(S<n)).all(1); Sc=np.clip(S,0,n-1); sg=FIRST[L]+Sc[:,0]+n*(Sc[:,1]+n*Sc[:,2])
                t=v.taps[tvi(-o)][g]; ps=(t[:,0]&0xffff)/65535; vs=(t[:,0]>>16)&63; code=(t[:,1]&255).astype(int); fr=(t[:,0]>>24)/255; par=((t[:,0]>>22)&1)==1
                E=np.zeros((N,3)); A=np.zeros(N)
                for k in range(6):
                    on=ing&((vs>>k)&1==1); r=np.where(on,rate[sg,k],0)*np.where((v.vis[sg,k]>>np.uint32(13))&1==1,1-ps,1); A+=r; E+=r[:,None]*R(sg,k)
                hg,hs,hok=lookup(code,c,L); hok&=~par
                if L<2:
                    GG=v.grids[L+1]; pc=np.clip(np.floor((G[:3]+(S+.5)*G[3]-GG[:3])/GG[3]).astype(int),0,SIDE[L+1]-1); a_,b_,ok_=lookup(code,pc,L+1); hg=np.where(par,a_,hg); hs=np.where(par,b_,hs); hok=np.where(par,ok_,hok)
                r=np.where(hok,fr*closer[hg,hs],0); A+=r; E+=r[:,None]*R(hg,hs)
                cl=1-ps; sep=ing&(cl>0)&(A<cl)&((t[:,1]>>8)&1==1)
                over=A>1; E=np.where(over[:,None],E/np.maximum(A,1e-9)[:,None],E); A=np.minimum(A,1)
                if tuple(o) not in om: om[tuple(o)]=openmask(v,L,o)
                E2,A2=hidden(sg,ing,vs,om[tuple(o)],E,A,cl)
                if stats is not None:
                    add=w*((E2-E)@LUM); sc=np.where(A>0,cl/np.maximum(A,1e-9),0)
                    stats.setdefault('sep',[]).extend((float(add[i]),L,c[i].tolist(),d,(c[i]+o).tolist(),round(float(sc[i]),1),bool(code[i]<162 and closer[hg[i],hs[i]]>0),int(vs[i])) for i in np.nonzero(sep&(add>.5)&(sc>5))[0])
                E=np.where(sep[:,None],E2,E); A=np.where(sep,A2,A); orph+=np.where(sep&(A<=0),w*cl,0)
                sumE+=w*E; pt+=w*(np.minimum(ps,1-A)+A)
            sv=(selft[:,0]>>16)&63; E=np.zeros((N,3)); A=np.zeros(N)
            for k in range(6):
                r=np.where((sv>>k)&1==1,rate[g,k],0); A+=r; E+=r[:,None]*R(g,k)
            over=A>1; E=np.where(over[:,None],E/np.maximum(A,1e-9)[:,None],E); A=np.minimum(A,1)
            keep=np.where(pt>1e-6,np.minimum(1,(1-A)/np.maximum(pt,1e-6)),1)
            if (0,0,0) not in om: om[0,0,0]=openmask(v,L,np.zeros(3,int))
            tgt=A+np.minimum(orph,np.maximum(0,1-pt-A)); f=(A>0)&(orph>0)
            sE,_=hidden(g,np.ones(N,bool),sv,om[0,0,0],E,A,tgt); sE=np.where(f[:,None],sE,E)
            if stats is not None:
                add=(sE-E)@LUM; sc=tgt/np.maximum(A,1e-9); stats.setdefault('orphan',[]).extend((float(add[i]),L,c[i].tolist(),d,None,round(float(sc[i]),1)) for i in np.nonzero(f&(add>.5)&(sc>5))[0])
            hE=np.zeros((N,3))
            if L<2:
                ps=(selft[:,0]&0xffff)/65535; code=(selft[:,1]&255).astype(int); par=((selft[:,0]>>22)&1)==1; pc=np.clip(np.floor((ctr-v.grids[L+1][:3])/v.grids[L+1][3]).astype(int),0,SIDE[L+1]-1)
                hg,hs,hok=lookup(code,c,L); a_,b_,ok_=lookup(code,pc,L+1); hg=np.where(par,a_,hg); hs=np.where(par,b_,hs); hok=np.where(par,ok_,hok)
                r=np.where(hok&(share<1),(selft[:,0]>>24)/255*closer[hg,hs],0); B=r; b0=r[:,None]*R(hg,hs); cl=1-ps
                f=(B>0)&(B<cl); h1=np.where(f[:,None],b0*(cl/np.maximum(B,1e-12))[:,None],b0)
                own,_=hidden(g,np.ones(N,bool),sv,om[0,0,0],E,A,np.where(A>0,cl,0)); own0=own
                # ownLight is the mean
                nofill=(B<=0)&(ps<1)&(A>0); ol=E/np.maximum(A,1e-12)[:,None]*cl[:,None]
                hE=np.where(nofill[:,None],ol,h1)
                if stats is not None:
                    for nm,m,x0,sc in (('handhit',f,b0,cl/np.maximum(B,1e-9)),('handown',nofill,A[:,None]*E*0+np.minimum(A,cl)[:,None]*E/np.maximum(A,1e-12)[:,None],cl/np.maximum(A,1e-9))):
                        add=(1-share)*((hE-x0)@LUM); stats.setdefault(nm,[]).extend((float(add[i]),L,c[i].tolist(),d,None,round(float(sc[i]),1)) for i in np.nonzero((share<1)&m&(add>.5)&(sc>5))[0])
            tot=share[:,None]*(keep[:,None]*sumE+sE)+(1-share)[:,None]*hE
            got=np.stack([np.frombuffer((P[:,0]&0xffff).astype(np.uint16).tobytes(),np.float16),np.frombuffer((P[:,0]>>16).astype(np.uint16).tobytes(),np.float16),np.frombuffer((P[:,1]&0xffff).astype(np.uint16).tobytes(),np.float16)],-1).astype(float)
            out[L,d]=(tot,got,share)
    return out
