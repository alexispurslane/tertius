import json,sys,glob,statistics as st
d=sys.argv[1]
def pm(p): return {x['pass']:x['medianMs'] for x in json.load(open(p))['passes']}
slow=pm(f"{d}/main-a/run-5/gpu-timings.json")
fast=[pm(p) for p in glob.glob(f"{d}/main-*/run-*/gpu-timings.json") if not p.endswith("main-a/run-5/gpu-timings.json")]
for n in ["shadow maps","G-buffer","screen probes","leaving light","back faces","composite","FSR 3.1","screen probes: rays","screen probes: integration"]:
    f=st.mean(x.get(n,0) for x in fast); print(f"{n:28s} slow run {slow[n]:.3f} other 11 runs {f:.3f} ({(slow[n]/f-1)*100:+.1f}%)")
