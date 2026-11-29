import sys
exec(open("tools/readerlib.py").read())
c = np.array([int(v) for v in sys.argv[3:6]]); dd = int(sys.argv[6])
st = step(dd); print("direction", dd, "step", st)
eye = np.array([float(v) for v in meta[0:3]]); g = F[4 * level: 4 * level + 4]; corner = eye + g[:3]; cw = g[3]
print("cell ref world", (corner + (c + REF) * cw).round(3), "own field red", outgoing_red(level, c, dd))
for i in range(4):
    fr, off = tap(st, i)
    if fr == 0: continue
    passing, shows, hits = link(level, c, off + REF, REF, np.minimum(off, 0), np.maximum(off, 0), -1)
    sh = [(round(s,3), p["c"], p["s"], round(plate_red(p),3), round(float(p["area"] @ st),3)) for s, p in shows]
    print(f"tap {tuple(off)} frac {fr:.3f} upwind red {outgoing_red(level, c + off, dd):.4g} pass {passing:.3f} shows {sh} hits {[(round(h[0],3), round(h[1],3), h[2], h[3]['c'], h[3]['s']) for h in hits]}")
