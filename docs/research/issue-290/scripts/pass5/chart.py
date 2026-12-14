import json, math, sys
d = json.load(open(sys.argv[1]))
rows = list(range(178, 201))
W, H, L, R, T, B = 700, 300, 56, 150, 14, 40
lo, hi = math.log10(0.02), math.log10(30)
def x(r): return L + (r - 178) / 22 * (W - L - R)
def y(v): return T + (hi - math.log10(max(v, 0.02))) / (hi - lo) * (H - T - B)
series = [('main-walk', 'main, walk frame 79', 'var(--chart-2)', '6 4'), ('main-still', 'main, settled still', 'var(--chart-2)', ''),
          ('s-walk', 'branch, walk frame 79', 'var(--chart-1)', '6 4'), ('s-still', 'branch, settled still', 'var(--chart-1)', '')]
s = [f'<svg viewBox="0 0 {W} {H}" width="100%" height="{H}" style="font-family:var(--font-sans);font-size:11px">']
s.append(f'<rect x="{x(186)}" y="{T}" width="{x(199)-x(186)}" height="{H-T-B}" fill="var(--muted)" opacity="0.5"/>')
s.append(f'<text x="{x(192.5)}" y="{T+14}" text-anchor="middle" fill="var(--muted-foreground)">the test\'s band (rows 186 to 199)</text>')
for v in (0.03, 0.1, 0.3, 1, 3, 10, 30):
    s.append(f'<line x1="{L}" x2="{W-R}" y1="{y(v)}" y2="{y(v)}" stroke="var(--border)"/><text x="{L-6}" y="{y(v)+4}" text-anchor="end" fill="var(--muted-foreground)">{v:g}</text>')
for r in range(178, 201, 2):
    s.append(f'<text x="{x(r)}" y="{H-B+16}" text-anchor="middle" fill="var(--muted-foreground)">{r}</text>')
s.append(f'<text x="{(L+W-R)/2}" y="{H-6}" text-anchor="middle" fill="var(--muted-foreground)">image row (down the floor, away from the lamp)</text>')
s.append(f'<text x="14" y="{(H-B+T)/2}" transform="rotate(-90 14 {(H-B+T)/2})" text-anchor="middle" fill="var(--muted-foreground)">luminance (log)</text>')
for i, (k, name, col, dash) in enumerate(series):
    pts = ' '.join(f'{x(r):.1f},{y(d[k][r-174]):.1f}' for r in rows)
    s.append(f'<polyline points="{pts}" fill="none" stroke="{col}" stroke-width="2" stroke-dasharray="{dash}"/>')
    ly = T + 30 + i * 18
    s.append(f'<line x1="{W-R+10}" x2="{W-R+34}" y1="{ly}" y2="{ly}" stroke="{col}" stroke-width="2" stroke-dasharray="{dash}"/><text x="{W-R+40}" y="{ly+4}" fill="var(--foreground)">{name}</text>')
s.append('</svg>')
open(sys.argv[2], 'w').write('<!doctype html><html><body>' + ''.join(s) + '</body></html>')
