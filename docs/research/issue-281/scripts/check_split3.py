exec(open(__file__.replace('check_split3','check_split')).read().split('for r in [0.25,0.38,0.5]:')[0])
def run(label, est):
  worst=0
  for r in [0.25,0.3,0.38,0.45,0.5]:
    a=r*r
    for deg in range(0,84,4):
      v,vh,cosC,sinC,sinV,split,s=frame(np.radians(deg),a)
      if not split: continue
      N=200000;u1,u2=rng.random(N),rng.random(N)
      E=w(v,full(vh,a,u1,u2),a).mean(); Ec=s*w(v,core(vh,a,cosC,sinC,sinV,u1,u2),a).mean()
      worst=max(worst,abs((Ec+est(v,vh,a,s))/E-1))
  print(label, f"worst {worst:.4f}")
def norm(M):
  def f(v,vh,a,s):
    i=np.arange(M);hs=full(vh,a,(i+0.5)/M,np.mod(i*0.6180339887,1)); out=hs[:,2]<CC
    return (1-s)*w(v,hs[out],a).mean()
  return f
def first(K,M):
  def f(v,vh,a,s):
    i=np.arange(M);hs=full(vh,a,(i+0.5)/M,np.mod(i*0.6180339887,1)); hs=hs[hs[:,2]<CC][:K]
    return (1-s)*w(v,hs,a).mean()
  return f
run("norm32",norm(32)); run("norm64",norm(64)); run("first16of128",first(16,128))
