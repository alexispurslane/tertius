import json,sys
S,D=sys.argv[1:3]
h=json.load(open(f'{D}/still-handoff540.json')); pre=[s for s in h['steps'] if s['do']!='capture'][:-1]
st=pre+[{"do":"run","ticks":10}]
for i in range(180): st+=[{"do":"run","ticks":1},{"do":"capture","name":f"handoff-{i:06d}"}]
json.dump({"scene":h['scene'],"window":{"width":1280,"height":720},"steps":st},open(f'{S}/short/film-handoff.json','w'))
w=json.load(open(f'{D}/walk-126.json')); print(w['scene'],w.get('window'),[s for s in w['steps']][-6:], sum(s['do']=='capture' for s in w['steps']))
e=json.load(open(f'{D}/still-cabin.json')); st=[s for s in e['steps'] if s['do']!='capture']
st[-1]={"do":"run","ticks":250}
for i in range(180): st+=[{"do":"run","ticks":1},{"do":"capture","name":f"exit-{i:06d}"}]
json.dump({"scene":e['scene'],"window":{"width":1280,"height":720},"steps":st},open(f'{S}/short/film-exit.json','w'))
