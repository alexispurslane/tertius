import json,sys
S,D,K=sys.argv[1:4]
w=json.load(open(f'{D}/walk-126.json')); c=json.load(open(f'{S}/short/cabin.json')); n=sum(s['do']=='capture' for s in c['steps'])
st=[]
for s in w['steps']:
    if s['do']=='capture':
        if s['name'].endswith('000030'): break
        continue
    st.append(s)
st+=[{"do":"capture","name":f"w30-{i:06d}"} for i in range(n)]
json.dump({"scene":w['scene'],"window":c['window'],"steps":st},open(f'{S}/short/w30.json','w')); print(n)
q=[]
for v,t,z in (('o','to',0),('a','ta',0),('n','ta',2),('b','tb',0)):
    q.append(f"{S}/{t} {S}/short/w30.json {K}/w30-{v}-r1 TERTIUS_RESEARCH_READ=1 'TERTIUS_RESEARCH_P={z};0;0;0' --exposure 0 --bloom off")
    q.append(f"{S}/{t} {S}/short/w30.json {K}/w30-{v}-r8 TERTIUS_RESEARCH_READ=8 'TERTIUS_RESEARCH_P={z};0;0;0' --exposure 4.0428934 --bloom off")
    q.append(f"{S}/{t} {S}/short/w30.json {K}/w30-{v} 'TERTIUS_RESEARCH_P={z};0;0;0' --exposure 4.0428934")
for r in (4,5,6): q.append(f"{S}/to {S}/short/w30.json {K}/w30-o-r{r} TERTIUS_RESEARCH_READ={r} --exposure 0 --bloom off")
open(f'{S}/qw30','w').write('\n'.join(q)+'\n')
