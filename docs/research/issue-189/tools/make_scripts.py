# Tool code (#189): writes the still scripts: a frozen world, 90 captures to settle the exposure.
import json, sys
out = sys.argv[1]
walk_src = sys.argv[2]
def still(scene, prefix, name, w=1920, h=1080, n=90):
    steps = prefix + [{"do": "capture", "name": f"{name}-{i:06d}"} for i in range(n)]
    json.dump({"scene": scene, "window": {"width": w, "height": h}, "steps": steps}, open(f"{out}/still-{name}.json", "w"), indent=1)
cab = [{"do": "camera", "entity": "cabin-camera"},
       {"do": "post", "to": {"kind": "entity", "id": "person"}, "event": "LeaveShip", "payload": None},
       {"do": "run", "ticks": 399}]
still("demo-exit", cab, "cabin")
still("demo-exit", cab + [{"do": "camera", "entity": "deck-camera"}], "deck")
still("rigs-crowd", [{"do": "run", "ticks": 60}], "crowd")
walk = json.load(open(walk_src))["steps"]
i = [k for k, s in enumerate(walk) if s.get("do") == "capture" and s["name"].endswith("000126")][0]
pre = [s for s in walk[:i] if s.get("do") not in ("capture", "dump")]
still("demo-surface", pre, "cockpit")
hand = [{"do": "camera", "entity": "overview"}, {"do": "run", "ticks": 90},
        {"do": "camera", "entity": "sky-camera"}, {"do": "run", "ticks": 60},
        {"do": "camera", "entity": "follow-camera"}, {"do": "run", "ticks": 82},
        {"do": "camera", "entity": "terminal-camera"}, {"do": "run", "ticks": 229},
        {"do": "camera", "entity": "follow-camera"}, {"do": "run", "ticks": 79}]
still("demo-surface", hand, "handoff540")
still("orbit", [{"do": "camera", "entity": "person"}, {"do": "run", "ticks": 30}], "orbitcabin")
