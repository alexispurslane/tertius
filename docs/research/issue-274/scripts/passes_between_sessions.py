import json,sys,glob,statistics as st
def load(paths):
    runs=[json.load(open(p)) for p in paths]
    names=[x['pass'] for x in runs[0]['passes']]
    return {n: st.mean([{x['pass']:x['medianMs'] for x in r['passes']}.get(n,0) for r in runs]) for n in names}
a=load([f"{sys.argv[1]}/main/run-{i}/gpu-timings.json" for i in range(1,6)])
b=load(glob.glob(f"{sys.argv[2]}/main-*/run-*/gpu-timings.json"))
rows=sorted(((a[n]-b.get(n,0),n,a[n],b.get(n,0)) for n in a), reverse=True)
tot=sum(r[0] for r in rows)
print(f"sum of pass differences {tot:+.3f} ms")
for d,n,x,y in rows[:12]: print(f"{n:32s} slow {x:.3f} fast {y:.3f} diff {d:+.3f} ({d/y*100 if y else 0:+.1f}%)")
