import sys, struct, numpy as np
D=sys.argv[1]
def frame(n):
    b=open(f"{D}/{n}.frame.f32","rb").read(); W,H=struct.unpack("ii",b[:8]); a=np.frombuffer(b[8:],np.float32).reshape(H,W,2); return a[...,0].astype(float)
ex=frame("F_exact"); tr=frame("F_truth")
for n in sys.argv[2:]:
    da=frame(n); m=(da-ex>0.1)&(da-tr>0.1)&np.isfinite(ex)
    ys,xs=np.nonzero(m); print(n, m.sum())
    # coarse clusters on a 20 px grid
    from collections import Counter
    c=Counter(zip(ys//20,xs//20))
    for (by,bx),k in c.most_common(8):
        sel=(ys//20==by)&(xs//20==bx); i=np.nonzero(sel)[0][len(np.nonzero(sel)[0])//2]
        print(f"  block y{by*20} x{bx*20}: {k} px, e.g. x={xs[i]} y={ys[i]} da={da[ys[i],xs[i]]:.3f} exact={ex[ys[i],xs[i]]:.3f} truth={tr[ys[i],xs[i]]:.3f}")
