# Research code (#282). sm.py <scratch>: per tree, the shadow pass's mean and p95 over the runs of the A/B folders ab282 and ab282b.
import json,glob,statistics,sys
B=sys.argv[1]
for D in ['ab282','ab282b']:
    for tree in ['main','held']:
        m=[];p=[]
        for f in sorted(glob.glob(f'{B}/{D}/out/{tree}/run-*/gpu-timings.json')):
            j=json.load(open(f)); s=[x for x in j['passes'] if x['pass']=='shadow maps'][0]; m.append(s['meanMs']); p.append(s['p95Ms'])
        print(D,tree,'shadow maps mean median %.3f p95 median %.3f p95 runs %s'%(statistics.median(m),statistics.median(p),[round(x,3) for x in p]))
