import json, sys
steps=[{"do":"camera","entity":"person"},{"do":"run","ticks":30},{"do":"run","ticks":12*20793}]
def mm(dx,dy): return {"do":"post","to":{"kind":"topic","name":"input"},"event":"InputEvent","payload":{"kind":"mouseMove","delta":[dx,dy]}}
for p,dy in (("level",0.0),("down",-87.2665)):
    if dy: steps.append(mm(0.0,dy))
    for i in range(12):
        steps.append(mm(104.7198,0.0)); steps.append({"do":"run","ticks":2})
        steps.append({"do":"film","name":f"{p}-{i:02d}","frames":20,"every":1})
json.dump({"scene":"orbit","window":{"width":1280,"height":720},"steps":steps},open(sys.argv[1],'w'),indent=1)
