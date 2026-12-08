# classes.py <diag run>: per sample and level kind, the in-front weight of each class of line, and the false blocks' distances.
import json, sys, collections
rows = json.load(open(sys.argv[1] + "/rows.json"))
by = collections.defaultdict(lambda: collections.defaultdict(float)); far = collections.defaultdict(list)
for r in rows:
    key = (r["scene"], r["i"], r["level"], r["kind"])
    crossed = r["crossesAt"] is not None
    if r.get("open"):
        c = "open, crosses mesh (leak)" if crossed else "open, clear (right)"
    else:
        c = "blocked, crosses mesh (right)" if crossed else "blocked, clear (false)"
        if not crossed:
            far[key].append((round(r["dmesh"] * 100, 1), "set" if r["bit"] else "cover", round(r["cos"], 2), r["grid"], r["planes"], r["surfaces"]))
    by[key][c] += r["w"]
for k in sorted(by):
    tot = sum(by[k].values())
    print(k, {c: round(w / tot, 2) for c, w in sorted(by[k].items())}, "false hits (cm from mesh, square, cos, grid, planes, surfaces):", far.get(k, []))
print()
# The read of each sample and level kind with the planes' shares against the true mesh's visibility (the exact reader).
reads = collections.defaultdict(lambda: [0.0, 0.0, 0.0, 0.0, 0.0])
for r in rows:
    k = (r["scene"], r["i"], r["level"], r["kind"])
    x = reads[k]; x[0] += r["w"]
    x[1] += r["w"] * r["share"]; x[2] += r["w"] * r["share"] * r.get("lum", 0)
    v = 1.0 if r["crossesAt"] is None else 0.0
    x[3] += r["w"] * v; x[4] += r["w"] * v * r.get("lum", 0)
for k in sorted(reads):
    wf, wv, lv, we, le = reads[k]
    print(k, f"planes: seen {min(1, wv / (0.25 * wf)):.2f} light {lv / max(wv, 0.25 * wf):.3g}   true mesh: seen {min(1, we / (0.25 * wf)):.2f} light {le / max(we, 0.25 * wf):.3g}")
