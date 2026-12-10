# chart.py <w30.json> <cabin.json> <out.svg>: the straight read of each place (bound.py) against the traced light from
# outside the box, for today's store, the oracle and the two deep stores. One grouped bar chart, as plain SVG.
import json, sys
w, c = json.load(open(sys.argv[1])), json.load(open(sys.argv[2]))
P = [('Walk 2.9 m', w['walk cell 2078']), ('Walk 3.9 m', w['walk cell 1754']), ('Walk 4.9 m', w['walk cell 1430']), ('Walk 5.9 m', w['walk cell 1106']),
     ('Floor, left', c['near floor left']), ('Floor, middle', c['near floor middle']), ('Floor, right', c['near floor right_of_line']),
     ('Cabin 6.4 m', c['row 6.4 m']), ('Lamp housing', w['housing underside'])]
K = [('today', 'Today: one surface'), ('oracle', 'Oracle: the true first surface'), ('deep', 'Deep store, as specified'), ('deep_backs', 'Deep store, a back on every surface')]
Wd, Hd, L, R, T, B, top = 900, 420, 56, 16, 64, 78, 2.0
gw = (Wd - L - R) / len(P); bw = (gw - 18) / len(K); y = lambda v: T + (Hd - T - B) * (1 - min(v, top) / top)
o = [f'<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 {Wd} {Hd}" width="{Wd}" height="{Hd}" font-family="system-ui, sans-serif" font-size="12">',
     '<style>.s{fill:#ffffff}.t1{fill:#1f1f1f}.t2{fill:#6b6b6b}.g{stroke:#e3e3e3}.ref{stroke:#1f1f1f}.c1{fill:#257de0}.c2{fill:#f47230}.c3{fill:#00b894}.c4{fill:#f2a600}',
     '@media (prefers-color-scheme: dark){.s{fill:#191919}.t1{fill:#efefef}.t2{fill:#9c9c9c}.g{stroke:#333333}.ref{stroke:#efefef}.c1{fill:#338ced}.c2{fill:#e76624}.c3{fill:#00a888}.c4{fill:#d28e05}}</style>',
     f'<rect class="s" width="{Wd}" height="{Hd}"/>',
     f'<text class="t1" x="{L}" y="22" font-size="14" font-weight="600">Far light from outside the box, read straight at the box\'s face, over the traced light</text>',
     f'<text class="t2" x="{L}" y="40">1 = the path tracer. Bars past {top:g} are cut, with their value above.</text>']
for v in (0, .5, 1, 1.5, 2):
    o.append(f'<line class="{"ref" if v == 1 else "g"}" x1="{L}" x2="{Wd - R}" y1="{y(v):.1f}" y2="{y(v):.1f}" stroke-width="{1.5 if v == 1 else 1}"{" stroke-dasharray=\"4 3\"" if v == 1 else ""}/>')
    o.append(f'<text class="t2" x="{L - 8}" y="{y(v) + 4:.1f}" text-anchor="end">{v:g}</text>')
for i, (name, r) in enumerate(P):
    x0 = L + i * gw + 9; tr = r['traced']
    for j, (k, _) in enumerate(K):
        v = r['straight'][k] / tr; x = x0 + j * bw; h = y(0) - y(v)
        o.append(f'<path class="c{j + 1}" d="M{x + 1:.1f},{y(0):.1f} v{-h + 3:.1f} q0,-3 3,-3 h{bw - 8:.1f} q3,0 3,3 v{h - 3:.1f} z"><title>{name}, {K[j][1]}: {v:.2f}</title></path>')
        if v > top: o.append(f'<text class="t1" x="{x + bw / 2:.1f}" y="{y(top) - 4:.1f}" text-anchor="middle" font-size="10">{v:.1f}</text>')
    o.append(f'<text class="t1" x="{x0 + 2 * bw:.1f}" y="{Hd - B + 18}" text-anchor="middle">{name}</text>')
lx = L
for j, (_, lab) in enumerate(K):
    o.append(f'<rect class="c{j + 1}" x="{lx}" y="{Hd - 30}" width="12" height="12" rx="2"/><text class="t1" x="{lx + 18}" y="{Hd - 20}">{lab}</text>'); lx += 30 + 7.2 * len(lab)
o.append('</svg>'); open(sys.argv[3], 'w').write('\n'.join(o))
