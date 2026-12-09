# Tool code (#189): the ground-row chart at tick 540 as a standalone SVG: luma in levels of 255 against the Chebyshev
# distance from the volume box's center, for main and the prototype's variants.   chart.py <row.json> <out.svg>
import sys, json
rows = [d for d in json.load(open(sys.argv[1])) if 3.0 <= d['cheb'] <= 12.0]
series = [('A', 'main', '#257de0'), ('a', '(a) border, full store', '#f47230'), ('b', '(b) border, cut store', '#00b894'),
          ('Da', 'option a + D', '#f2a600'), ('Da05', 'option a + D, read span 0.5', '#ee7fac')]
W, H, L, R, T, B = 860, 420, 64, 210, 40, 56
x0, x1, y0, y1 = 3.0, 12.0, 0.0, 40.0
X = lambda v: L + (v - x0) / (x1 - x0) * (W - L - R)
Y = lambda v: H - B - (min(v, y1) - y0) / (y1 - y0) * (H - T - B)
o = [f'<svg xmlns="http://www.w3.org/2000/svg" width="{W}" height="{H}" viewBox="0 0 {W} {H}" font-family="system-ui, sans-serif">',
     f'<rect width="{W}" height="{H}" fill="#ffffff"/>',
     f'<text x="{L}" y="22" font-size="15" fill="#191919" font-weight="600">Shadowed ground at tick 540, column x = 0.2 of the frame</text>']
for v in range(0, 41, 10):
    o.append(f'<line x1="{L}" x2="{W-R}" y1="{Y(v)}" y2="{Y(v)}" stroke="#e6e6e6"/>')
    o.append(f'<text x="{L-8}" y="{Y(v)+4}" font-size="12" fill="#666666" text-anchor="end">{v}</text>')
for v in range(3, 13):
    o.append(f'<text x="{X(v)}" y="{H-B+18}" font-size="12" fill="#666666" text-anchor="middle">{v}</text>')
o.append(f'<text x="{(L+W-R)/2}" y="{H-12}" font-size="12" fill="#666666" text-anchor="middle">Chebyshev distance from the box center (m)</text>')
o.append(f'<text x="16" y="{(T+H-B)/2}" font-size="12" fill="#666666" text-anchor="middle" transform="rotate(-90 16 {(T+H-B)/2})">luma (levels of 255)</text>')
for v, label in ((7.5, 'read ends (span 1.5)'), (8.5, 'read ends (span 0.5)'), (9.0, 'box edge')):
    o.append(f'<line x1="{X(v)}" x2="{X(v)}" y1="{T}" y2="{H-B}" stroke="#999999" stroke-dasharray="4 4"/>')
    o.append(f'<text x="{X(v)+4}" y="{Y({7.5: 7, 8.5: 4.5, 9.0: 2}[v])}" font-size="11" fill="#666666">{label}</text>')
for key, name, color in series:
    pts = ' '.join(f'{X(d["cheb"]):.1f},{Y(d[key]):.1f}' for d in sorted(rows, key=lambda d: d['cheb']))
    o.append(f'<polyline points="{pts}" fill="none" stroke="{color}" stroke-width="2" stroke-linejoin="round"/>')
ly = T + 10
for key, name, color in series:
    o.append(f'<line x1="{W-R+14}" x2="{W-R+34}" y1="{ly}" y2="{ly}" stroke="{color}" stroke-width="3"/>')
    o.append(f'<text x="{W-R+40}" y="{ly+4}" font-size="12" fill="#191919">{name}</text>')
    ly += 20
o.append(f'<text x="{W-R+14}" y="{ly+14}" font-size="11" fill="#666666">Past 11.5 m the ground</text>')
o.append(f'<text x="{W-R+14}" y="{ly+28}" font-size="11" fill="#666666">leaves the shadow (205+).</text>')
o.append('</svg>')
open(sys.argv[2], 'w').write('\n'.join(o))
