"""Tool code of #73: the timing job's runs by mode, and rule (a)'s pairs in the same mode.
usage: modes73.py <job out folder> <rounds>"""
import json, statistics as S, sys
out, rounds = sys.argv[1], int(sys.argv[2])
T = tuple(sys.argv[3].split(","))
V = "directional light volume"
def run(t, k):
    d = json.load(open(f"{out}/{t}/run-{k}/gpu-timings.json"))
    p = {x["pass"]: x["medianMs"] for x in d["passes"]}
    vol = sum(v for n, v in p.items() if n.startswith(V))
    slow = p["screen trace resolve"] > 0.12
    return dict(frame=d["frame"]["medianMs"], sum=sum(p.values()), vol=vol, slow=slow, p=p)
R = {(t, k): run(t, k) for t in T for k in range(1, rounds + 1)}
print("| round | " + " | ".join(f"{t} mode, sum, volume" for t in T) + " |")
print("|---|---|---|---|")
for k in range(1, rounds + 1):
    print(f"| {k} | " + " | ".join(f"{'slow' if R[t,k]['slow'] else 'fast'}, {R[t,k]['sum']:.3f}, {R[t,k]['vol']:.3f}" for t in T) + " |")
print()
for t in T:
    rs = [R[t, k] for k in range(1, rounds + 1)]
    print(f"{t}: slow {sum(r['slow'] for r in rs)} of {rounds}; plain medians: frame {S.median(r['frame'] for r in rs):.3f}, "
          f"sum {S.median(r['sum'] for r in rs):.3f}, volume {S.median(r['vol'] for r in rs):.3f}")
    for mode in (False, True):
        m = [r for r in rs if r["slow"] == mode]
        if m:
            print(f"   {'slow' if mode else 'fast'} ({len(m)}): sum {S.median(r['sum'] for r in m):.3f}, volume {S.median(r['vol'] for r in m):.3f}")
print()
for a, b in ((T[1], T[0]),):
    ds = [(k, R[a, k]["sum"] - R[b, k]["sum"], R[a, k]["vol"] - R[b, k]["vol"], R[a, k]["slow"]) for k in range(1, rounds + 1)
          if R[a, k]["slow"] == R[b, k]["slow"]]
    print(f"{a} - {b}, same-mode rounds {[k for k, *_ in ds]}: sum {[round(d, 3) for _, d, _, _ in ds]} median "
          f"{S.median(d for _, d, _, _ in ds):+.3f}; volume {[round(v, 3) for _, _, v, _ in ds]} median {S.median(v for _, _, v, _ in ds):+.3f}" if ds else f"{a} - {b}: no same-mode round")
print()
steps = sorted({n for r in R.values() for n in r["p"] if n.startswith(V)}, key=list(R[T[0], 1]["p"]).index)
print("| step | " + " | ".join(T) + " | head - main |")
print("|---|---|---|---|---|")
for n in steps:
    med = {t: S.median(R[t, k]["p"][n] for k in range(1, rounds + 1)) for t in T}
    print(f"| {n[len(V) + 2:] or '(rest)'} | {med[T[0]]:.3f} | {med[T[1]]:.3f} | {med[T[1]] - med[T[0]]:+.3f} |")
