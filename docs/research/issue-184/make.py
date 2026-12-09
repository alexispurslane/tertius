# Tool code: writes the still scripts of #184 (a frozen world, 90 captures to settle the exposure).
import json, sys, copy
out = sys.argv[1]
def still(scene, prefix, name, w=1920, h=1080):
    steps = prefix + [{"do": "capture", "name": f"{name}-{i:06d}"} for i in range(90)]
    json.dump({"scene": scene, "window": {"width": w, "height": h}, "steps": steps}, open(f"{out}/still-{name}.json", "w"), indent=1)
cab = [{"do": "camera", "entity": "cabin-camera"},
       {"do": "post", "to": {"kind": "entity", "id": "person"}, "event": "LeaveShip", "payload": None},
       {"do": "run", "ticks": 399}]
still("demo-exit", cab, "cabin")
still("demo-exit", cab + [{"do": "camera", "entity": "deck-camera"}], "deck")
still("rigs-crowd", [{"do": "run", "ticks": 60}], "crowd")
walk = json.load(open(f"{out}/walk.json"))
steps = walk["steps"]
# The walk's frames: each capture after the first follows a one-tick run. The cockpit still freezes at frame 127.
i = [k for k, s in enumerate(steps) if s.get("do") == "capture" and s["name"].endswith("000127")][0]
pre = [s for s in steps[:i] if s.get("do") != "capture"]
still("demo-surface", pre, "cockpit")
walk["window"] = {"width": 1920, "height": 1080}
json.dump(walk, open(f"{out}/walk1080.json", "w"), indent=1)
