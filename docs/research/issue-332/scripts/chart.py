# chart.py <pt dir> <out.svg>: foot luminance, engine over path trace, by gap, for the two scenes.
import sys, re
D, out = sys.argv[1], sys.argv[2]
LUM = (0.2126, 0.7152, 0.0722)
def table(path):
    lines = open(path).read().splitlines()
    head = next(l for l in lines if l.startswith('gap'))
    names = re.findall(r'(\S+:\S+)', head)
    rows = []
    for l in lines:
        m = re.match(r'(\d\.\d\d)-(\d\.\d\d)\s+\d+\s+([\d.]+) ([\d.]+) ([\d.]+)(.*)', l)
        if not m: continue
        pt = [float(m.group(i)) for i in (3, 4, 5)]
        nums = [float(x) for x in re.findall(r'[\d.]+', m.group(6).replace('(x pt)', ''))]
        lum = sum(a * b for a, b in zip(LUM, pt))
        mid = (float(m.group(1)) + float(m.group(2))) / 2
        vals = {n: sum(LUM[c] * nums[3 * k + c] * pt[c] for c in range(3)) / lum for k, n in enumerate(names)}
        rows.append((mid, vals))
    return rows
SERIES = [('main:off', 'contact occlusion off', '#257de0'), ('main:on', 'main (#308)', '#f47230'),
          ('fix2:on', '#332 own search', '#00b894'), ('rays:on', 'rays carry the open share', '#f2a600'),
          ('nodiv:on', 'no division', '#ee7fac')]
def data(scene):
    merged = {}
    for f in (f'cmp-{scene}.txt', f'cmp2-{scene}.txt', f'cmp-rays-{scene}.txt'):
        for mid, vals in table(f'{D}/{f}'):
            merged.setdefault(mid, {}).update(vals)
    return sorted(merged.items())
W, H, PW, PH, L, T = 1200, 520, 500, 360, 80, 70
y0, y1, x1 = 0.7, 1.5, 0.30
svg = [f'<svg xmlns="http://www.w3.org/2000/svg" width="{W}" height="{H}" font-family="DejaVu Sans" font-size="15">',
       f'<rect width="{W}" height="{H}" fill="#ffffff"/>']
for p, (scene, title) in enumerate((('emitterbox', 'Dark box under an emitter'), ('redjunction', 'Red wall junction'))):
    ox = L + p * (PW + 110)
    X = lambda x: ox + x / x1 * PW
    Y = lambda y: T + (y1 - y) / (y1 - y0) * PH
    svg.append(f'<text x="{ox}" y="{T - 30}" font-size="18" fill="#1a1a1a">{title}</text>')
    svg.append(f'<rect x="{ox}" y="{Y(1.05):.1f}" width="{PW}" height="{Y(0.95) - Y(1.05):.1f}" fill="#e8e8e8"/>')
    for g in (0.7, 0.8, 0.9, 1.0, 1.1, 1.2, 1.3, 1.4, 1.5):
        svg.append(f'<line x1="{ox}" x2="{ox + PW}" y1="{Y(g):.1f}" y2="{Y(g):.1f}" stroke="#d0d0d0" stroke-width="{1.5 if g == 1.0 else 0.7}"/>')
        svg.append(f'<text x="{ox - 8}" y="{Y(g) + 5:.1f}" text-anchor="end" fill="#666">{g:.1f}</text>')
    for g in (0, 0.05, 0.1, 0.15, 0.2, 0.25, 0.3):
        svg.append(f'<text x="{X(g):.1f}" y="{T + PH + 22}" text-anchor="middle" fill="#666">{int(g * 100)}</text>')
    svg.append(f'<text x="{ox + PW / 2}" y="{T + PH + 46}" text-anchor="middle" fill="#444">distance from the blocker (cm)</text>')
    svg.append(f'<text x="{ox + PW - 6}" y="{Y(1.05) - 5:.1f}" text-anchor="end" fill="#666" font-size="13">bar: trace ± 0.05</text>')
    rows = data(scene)
    for key, label, color in SERIES:
        pts = ' '.join(f'{X(m):.1f},{Y(min(max(v[key], y0), y1)):.1f}' for m, v in rows)
        svg.append(f'<polyline points="{pts}" fill="none" stroke="{color}" stroke-width="2.5"/>')
        for m, v in rows:
            svg.append(f'<circle cx="{X(m):.1f}" cy="{Y(min(max(v[key], y0), y1)):.1f}" r="4" fill="{color}" stroke="#fff" stroke-width="2"/>')
svg.append(f'<text x="{L - 60}" y="{T + PH / 2}" transform="rotate(-90 {L - 60} {T + PH / 2})" text-anchor="middle" fill="#444">engine over path trace (luminance)</text>')
for i, (key, label, color) in enumerate(SERIES):
    x = L + i * 220
    svg.append(f'<rect x="{x}" y="{H - 30}" width="18" height="4" rx="2" fill="{color}"/><text x="{x + 26}" y="{H - 23}" fill="#1a1a1a" font-size="14">{label}</text>')
svg.append('</svg>')
open(out, 'w').write('\n'.join(svg))
