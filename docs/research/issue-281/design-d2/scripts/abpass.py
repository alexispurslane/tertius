# abpass.py <ab-dir> <arm>...: the median over runs of each pass's median, per arm, and the frame median.
import json, statistics, sys, glob, os
o, arms = sys.argv[1], sys.argv[2:]
med, frame = {}, {}
for a in arms:
    per, fr = {}, []
    for f in sorted(glob.glob(os.path.join(o, "out", a, "run-*", "gpu-timings.json"))):
        j = json.load(open(f)); fr.append(j["frame"]["medianMs"])
        for p in j["passes"]:
            per.setdefault(p["pass"], []).append(p["medianMs"])
    med[a] = {k: statistics.median(v) for k, v in per.items()}
    frame[a] = (statistics.median(fr), fr)
print("frame median:", {a: round(frame[a][0], 3) for a in arms})
for a in arms: print(" ", a, [round(x, 3) for x in frame[a][1]])
names = list(med[arms[0]])
print(f"{'pass':34s}" + "".join(f"{a:>9s}" for a in arms) + "".join(f"{a+'-'+arms[0]:>14s}" for a in arms[1:]))
for k in names:
    v = [med[a].get(k, float('nan')) for a in arms]
    flag = "*" if max(v) - min(v) > 0.01 else " "
    if flag == "*" or "probe" in k or "resolve" in k:
        print(f"{flag}{k:33s}" + "".join(f"{x:9.3f}" for x in v) + "".join(f"{x - v[0]:+14.3f}" for x in v[1:]))
