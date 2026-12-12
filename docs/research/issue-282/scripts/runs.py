# Research code (#282). runs.py <scratch> <ab_run folder name>: per tree, the mean and p95 of each run's per-frame sum of the passes deformation..outlines (--gpu-run), which leaves out the capture pass.
import json,glob,statistics,sys
B=sys.argv[1]
D=sys.argv[2]
for tree in ['main','held']:
    rows=[]
    for p in sorted(glob.glob(f'{B}/{D}/out/{tree}/run-*/gpu-timings.json')):
        j=json.load(open(p)); r=[x for x in j.get('runs',[])][0]
        s=r['timing']; rows.append((s['meanMs'],s['p95Ms'],s['medianMs']))
    print(tree,'mean',[round(a,3) for a,_,_ in rows],'median of means %.3f'%statistics.median([a for a,_,_ in rows]),'| p95',[round(b,3) for _,b,_ in rows],'median of p95 %.3f'%statistics.median([b for _,b,_ in rows]))
