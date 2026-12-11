# chart2.py <dee-w30.json> <dee-cabin.json> <places.svg> <halls.svg>: design C, D and DX against the traced light at the
# measured places (today's store), and the far light that each puts inside the closed hall hall30 (halls_dee.py), as plain SVG.
import json, sys
w, c = json.load(open(sys.argv[1])), json.load(open(sys.argv[2]))
P = [('Walk 2.9 m', w['walk cell 2078']), ('Walk 3.9 m', w['walk cell 1754']), ('Walk 4.9 m', w['walk cell 1430']), ('Walk 5.9 m', w['walk cell 1106']),
     ('Floor, left', c['near floor left']), ('Floor, middle', c['near floor middle']), ('Floor, right', c['near floor right_of_line']),
     ('Cabin 6.4 m', c['row 6.4 m']), ('Lamp housing', w['housing underside'])]
K = [('straight', 'Straight read'), ('C', 'C: the sweep carries the radiance'), ('D', 'D: T_d times the table at the axis exit'), ('DX', 'DX: T_d times the table at the mean exit')]
STYLE = ('<style>.s{fill:#ffffff}.t1{fill:#1f1f1f}.t2{fill:#6b6b6b}.g{stroke:#e3e3e3}.ref{stroke:#1f1f1f}.c1{fill:#257de0}.c2{fill:#f47230}.c3{fill:#00b894}.c4{fill:#f2a600}'
         '@media (prefers-color-scheme: dark){.s{fill:#191919}.t1{fill:#efefef}.t2{fill:#9c9c9c}.g{stroke:#333333}.ref{stroke:#efefef}.c1{fill:#338ced}.c2{fill:#e76624}.c3{fill:#00a888}.c4{fill:#d28e05}}</style>')
def bar(o, cls, x, bw, y0, h, tip):
    o.append(f'<path class="{cls}" d="M{x + 1:.1f},{y0:.1f} v{-max(h, 3) + 3:.1f} q0,-3 3,-3 h{bw - 8:.1f} q3,0 3,3 v{max(h, 3) - 3:.1f} z"><title>{tip}</title></path>')
def legend(o, K, Wd, Hd, L):
    lx = L
    for j, (_, lab) in enumerate(K):
        o.append(f'<rect class="c{j + 1}" x="{lx}" y="{Hd - 30}" width="12" height="12" rx="2"/><text class="t1" x="{lx + 18}" y="{Hd - 20}">{lab}</text>'); lx += 30 + 6.6 * len(lab)
Wd, Hd, L, R, T, B, top = 1000, 430, 56, 16, 64, 78, 2.0
gw = (Wd - L - R) / len(P); bw = (gw - 18) / len(K); y = lambda v: T + (Hd - T - B) * (1 - min(v, top) / top)
o = [f'<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 {Wd} {Hd}" width="{Wd}" height="{Hd}" font-family="system-ui, sans-serif" font-size="12">', STYLE,
     f'<rect class="s" width="{Wd}" height="{Hd}"/>',
     f'<text class="t1" x="{L}" y="22" font-size="14" font-weight="600">Far light at each place from today\'s far store, over the traced light from outside the box</text>',
     f'<text class="t2" x="{L}" y="40">1 = the path tracer. Bars past {top:g} are cut, with their value above. The straight read is each place\'s own 16,384 lines.</text>']
for v in (0, .5, 1, 1.5, 2):
    o.append(f'<line class="{"ref" if v == 1 else "g"}" x1="{L}" x2="{Wd - R}" y1="{y(v):.1f}" y2="{y(v):.1f}" stroke-width="{1.5 if v == 1 else 1}"{" stroke-dasharray=\"4 3\"" if v == 1 else ""}/>')
    o.append(f'<text class="t2" x="{L - 8}" y="{y(v) + 4:.1f}" text-anchor="end">{v:g}</text>')
for i, (name, r) in enumerate(P):
    x0 = L + i * gw + 9; tr = r['traced']
    for j, (k, lab) in enumerate(K):
        v = r[k]['today'] / tr; x = x0 + j * bw; bar(o, f'c{j + 1}', x, bw, y(0), y(0) - y(v), f'{name}, {lab}: {v:.2f}')
        if v > top: o.append(f'<text class="t1" x="{x + bw / 2:.1f}" y="{y(top) - 4:.1f}" text-anchor="middle" font-size="10">{v:.1f}</text>')
    o.append(f'<text class="t1" x="{x0 + 2 * bw:.1f}" y="{Hd - B + 18}" text-anchor="middle">{name}</text>')
legend(o, K, Wd, Hd, L); o.append('</svg>'); open(sys.argv[3], 'w').write('\n'.join(o))
# The closed hall: hall30 from halls_dee.py (dee-halls.log); the truth inside is 0.
H = dict(C=(0.00430, 0.5049), D=(1.90170, 7.0136), DX=(0.01659, 2.8368)); brightest = 6.737
K2 = K[1:]; Wd2, Hd2, top2 = 1000, 380, 8.0; G = [('Mean over the hall\'s 1,296 cells', 0), ('Largest cell', 1)]
gw2 = (Wd2 - L - R) / 2; bw2 = (gw2 - 60) / 3; y2 = lambda v: T + (Hd2 - T - B) * (1 - min(v, top2) / top2)
o = [f'<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 {Wd2} {Hd2}" width="{Wd2}" height="{Hd2}" font-family="system-ui, sans-serif" font-size="12">', STYLE,
     f'<rect class="s" width="{Wd2}" height="{Hd2}"/>',
     f'<text class="t1" x="{L}" y="22" font-size="14" font-weight="600">Far light inside the closed hall hall30, where the truth is 0</text>',
     f'<text class="t2" x="{L}" y="40">The far lobe of the volume\'s cells inside the hall, all six sides. Dashed: the brightest lobe of the border table, {brightest}.</text>']
for v in (0, 2, 4, 6, 8):
    o.append(f'<line class="g" x1="{L}" x2="{Wd2 - R}" y1="{y2(v):.1f}" y2="{y2(v):.1f}"/><text class="t2" x="{L - 8}" y="{y2(v) + 4:.1f}" text-anchor="end">{v:g}</text>')
o.append(f'<line class="ref" x1="{L}" x2="{Wd2 - R}" y1="{y2(brightest):.1f}" y2="{y2(brightest):.1f}" stroke-dasharray="4 3" stroke-width="1.5"/>')
for i, (name, g) in enumerate(G):
    x0 = L + i * gw2 + 30
    for j, (k, lab) in enumerate(K2):
        v = H[k][g]; x = x0 + j * bw2; bar(o, f'c{j + 2}', x, bw2, y2(0), y2(0) - y2(v), f'{name}, {lab}: {v:.4g}')
        o.append(f'<text class="t1" x="{x + bw2 / 2:.1f}" y="{y2(v) - 6:.1f}" text-anchor="middle" font-size="11">{v:.3g}</text>')
    o.append(f'<text class="t1" x="{x0 + 1.5 * bw2:.1f}" y="{Hd2 - B + 18}" text-anchor="middle">{name}</text>')
lx = L
for j, (_, lab) in enumerate(K2):
    o.append(f'<rect class="c{j + 2}" x="{lx}" y="{Hd2 - 30}" width="12" height="12" rx="2"/><text class="t1" x="{lx + 18}" y="{Hd2 - 20}">{lab}</text>'); lx = lx + 330
o.append('</svg>'); open(sys.argv[4], 'w').write('\n'.join(o))
