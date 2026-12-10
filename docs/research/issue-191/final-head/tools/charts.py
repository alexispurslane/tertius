# Tool code (#191, criteria 1 and 3): the charts of criteria.md, from rows.json.   charts.py <rows.json> <out dir>
import sys, json, matplotlib
matplotlib.use('Agg')
import matplotlib.pyplot as plt
rows, out = json.load(open(sys.argv[1])), sys.argv[2]
BLUE, ORANGE, INK, GRAY, GRID = '#257de0', '#f47230', '#191919', '#666666', '#e6e6e6'
plt.rcParams.update({'font.family': 'sans-serif', 'font.size': 11, 'text.color': INK, 'axes.labelcolor': GRAY,
                     'xtick.color': GRAY, 'ytick.color': GRAY, 'axes.edgecolor': '#bbbbbb'})
def chart(file, title, ylabel, series, top, lo=4, hi=9, marks=False):
    fig, ax = plt.subplots(figsize=(8.6, 4.6), dpi=130)
    ax.axvspan(5, 8, color='#f3f3f3', zorder=0)
    ax.text(6.5, top * 0.975, 'the hand-over, 5 to 8 m', ha='center', va='top', color=GRAY, fontsize=10)
    for name, color, pts, (lx, ly) in series:
        ax.plot([p[0] for p in pts], [p[1] for p in pts], color=color, lw=2, label=name, solid_capstyle='round',
                marker='o' if marks else None, ms=7, mec='white', mew=1.5)
        ax.text(lx, ly, name, color=INK, fontsize=10.5, ha='center')
    ax.set_xlim(lo, hi); ax.set_ylim(0, top)
    ax.grid(axis='y', color=GRID, lw=0.8); ax.set_axisbelow(True); ax.tick_params(length=0)
    for s in ('top', 'right', 'left'): ax.spines[s].set_visible(False)
    ax.set_xlabel("distance from the outer grid's middle (m)"); ax.set_ylabel(ylabel)
    ax.set_title(title, loc='left', fontsize=12.5, color=INK, pad=12)
    ax.legend(frameon=False, loc='lower right')
    fig.tight_layout(); fig.savefig(f'{out}/{file}', facecolor='white'); plt.close(fig)
def line(scene, name, k): return [(float(b), v[k]) for b, v in rows[scene][name].items() if 4 <= float(b) <= 9]
Y = 'indirect diffuse light (scene units)'
chart('row-deck.png', "Deck's floor row: indirect diffuse light against distance", Y,
      [('main', BLUE, line('deck', 'main', 1), (4.5, 0.315)), ('new', ORANGE, line('deck', 'head', 1), (4.5, 0.385))], 0.5)
chart('row-deck-without-paint.png', "Deck's floor row, divided by the floor's diffuse color", Y,
      [('main', BLUE, line('deck', 'main', 2), (4.5, 7.6)), ('new', ORANGE, line('deck', 'head', 2), (4.5, 8.95))], 11)
chart('row-ground540.png', 'Shadowed ground at tick 540: indirect diffuse light against distance', Y,
      [('main', BLUE, line('handoff540', 'main', 1), (4.5, 0.57)), ('new', ORANGE, line('handoff540', 'head', 1), (4.5, 2.85))], 3.2)
ref = [(3, 9.648), (4, 9.858), (5, 10.168), (6, 10.260), (7, 10.308), (8, 10.456)]
field = [(3.25, 8.551), (4, 8.666), (5, 8.824), (6, 8.952), (7, 9.071), (7.75, 9.136)]
chart('reference-deck.png', "Deck's floor row: the field against the map captured at each floor point",
      'irradiance over pi (scene units)',
      [('map captured at the point', BLUE, ref, (4.2, 10.35)), ('field on the row (new)', ORANGE, field, (4.2, 8.0))], 12, 2.8, 8.3, True)
