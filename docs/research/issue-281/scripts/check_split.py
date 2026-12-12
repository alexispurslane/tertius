import numpy as np
rng=np.random.default_rng(1)
CT2=np.tan(np.radians(7.2))**2; CC=np.cos(np.radians(7.2))
def frame(thv,a):
    v=np.array([np.sin(thv),0,np.cos(thv)])
    vh=np.array([v[0]*a,v[1]*a,v[2]]); vh/=np.linalg.norm(vh)
    t=CT2/a/a; cosC=1/np.sqrt(1+t); sinC=np.sqrt(t)*cosC
    sinV=np.sqrt(max(1-vh[2]**2,0))
    split=cosC*vh[2]-sinC*sinV>=0
    s=2*vh[2]*sinC**2/(1+vh[2]) if split else 1
    return v,vh,cosC,sinC,sinV,split,s
def lift(vh,a,t1,t2):
    l=vh[0]**2+vh[1]**2
    T1=np.array([-vh[1],vh[0],0])/np.sqrt(l) if l>0 else np.array([1.,0,0])
    T2=np.cross(vh,T1)
    st=t1[:,None]*T1+t2[:,None]*T2+np.sqrt(np.maximum(0,1-t1**2-t2**2))[:,None]*vh
    h=np.stack([st[:,0]*a,st[:,1]*a,np.maximum(st[:,2],0)],1); return h/np.linalg.norm(h,axis=1)[:,None]
def full(vh,a,u1,u2):
    r=np.sqrt(u1);p=2*np.pi*u2;t1=r*np.cos(p);t2=r*np.sin(p);s=0.5*(1+vh[2])
    t2=(1-s)*np.sqrt(np.maximum(1-t1*t1,0))+s*t2; return lift(vh,a,t1,t2)
def core(vh,a,cosC,sinC,sinV,u1,u2):
    r=np.sqrt(u1);p=2*np.pi*u2
    return lift(vh,a,sinC*r*np.cos(p),cosC*sinV+sinC*vh[2]*r*np.sin(p))
def lam(c,a): t2=(1-c*c)/max(c*c,1e-9); return (-1+np.sqrt(1+a*a*t2))/2
def w(v,h,a):
    l=2*(h@v)[:,None]*h-v; nl=l[:,2]; nv=v[2]
    lv=lam(nv,a); ll=np.array([lam(c,a) for c in nl])
    return np.where(nl>0,(1+lv)/(1+lv+ll),0)
for r in [0.25,0.38,0.5]:
  a=r*r
  for deg in [0,30,50,60,70,75,80]:
    v,vh,cosC,sinC,sinV,split,s=frame(np.radians(deg),a)
    N=400000;u1,u2=rng.random(N),rng.random(N)
    hf=full(vh,a,u1,u2); inside=hf[:,2]>=CC
    wf=w(v,hf,a)
    E=wf.mean(); Ecore=(wf*inside).mean(); acc=inside.mean()
    hc=core(vh,a,cosC,sinC,sinV,u1,u2); 
    out=(hc[:,2]<CC-1e-6).mean()
    Ec=s*w(v,hc,a).mean() if split else E
    M=32;i=np.arange(M);hs=full(vh,a,(i+0.5)/M,np.mod(i*0.6180339887,1)); ins=hs[:,2]>=CC
    Et=(w(v,hs,a)*(~ins)).sum()/M if split else 0
    print(f"r{r} th{deg} split{int(split)} s={s:.4f} acc={acc:.4f} coreOut={out:.4f} E={E:.4f} Ecore(true)={Ecore:.4f} Ecore(ellipse)={Ec:.4f} Etail32={Et:.4f} sum/E={(Ec+Et)/E:.4f} tail(true)={E-Ecore:.4f}")
print("normalized tail")
for r in [0.25,0.3,0.38,0.45,0.5]:
  a=r*r
  for deg in [0,30,50,60,70,75,80]:
    v,vh,cosC,sinC,sinV,split,s=frame(np.radians(deg),a)
    N=400000;u1,u2=rng.random(N),rng.random(N)
    hf=full(vh,a,u1,u2); inside=hf[:,2]>=CC; wf=w(v,hf,a); E=wf.mean()
    for M in [32]:
      i=np.arange(M);hs=full(vh,a,(i+0.5)/M,np.mod(i*0.6180339887,1)); ins=hs[:,2]>=CC
      n=(~ins).sum(); Et=(1-s)*(w(v,hs,a)*(~ins)).sum()/max(n,1)
      print(f"r{r} th{deg} M{M} tailN={n} sum/E={(s*w(v,core(vh,a,cosC,sinC,sinV,u1,u2),a).mean()+Et)/E:.4f}")
