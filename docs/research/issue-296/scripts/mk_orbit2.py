import json
steps=[{"do":"camera","entity":"person"},{"do":"run","ticks":30}]
def mm(dx,dy): return {"do":"post","to":{"kind":"topic","name":"input"},"event":"InputEvent","payload":{"kind":"mouseMove","delta":[dx,dy]}}
for ph in range(16):
    if ph: steps.append({"do":"run","ticks":20793})
    for p,dy in (("level",0.0),("up",87.2665),("down",-174.533)):
        if dy: steps.append(mm(0.0,dy))
        for i in range(12):
            steps.append(mm(104.7198,0.0)); steps.append({"do":"run","ticks":2})
            steps.append({"do":"film","name":f"p{ph:02d}-{p}-{i:02d}","frames":20,"every":1})
    steps.append(mm(0.0,87.2665))
json.dump({"scene":"orbit","window":{"width":1280,"height":720},"steps":steps},open('orbit-sweep.json','w'),indent=1)
