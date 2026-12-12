# shares.py <ab-dir>...: the budget's share table (wiki rendering-performance, decision 11) per tree: the median over runs of each part.
import sys, json, glob, statistics as st
G = {'Probes': lambda n: n.startswith('screen probes') or n.startswith('ray scene'),
     'Reflections': lambda n: n in ('leaving light', 'reflection rays', 'screen trace resolve', 'reflection share', 'accumulate indirect specular'),
     'Shadows': lambda n: n in ('shadow maps', 'local shadows'), 'Direct light': lambda n: n in ('direct light', 'key and fill'), 'FSR': lambda n: n == 'FSR 3.1'}
print('| Scene | Tree | Span | ' + ' | '.join(G) + ' | The rest |'); print('|---|---|' + '---:|' * (len(G) + 2))
for ab in sys.argv[2:]:
    for tree in sys.argv[1].split(','):
        rows = []
        for f in sorted(glob.glob(f'{ab}/out/{tree}/run-*/gpu-timings.json')):
            d = json.load(open(f)); p = {x['pass']: x['medianMs'] for x in d['passes']}
            span = d['frame']['medianMs'] - p.get('capture', 0)
            parts = {g: sum(v for n, v in p.items() if fn(n)) for g, fn in G.items()}
            rows.append((span, parts))
        span = st.median(r[0] for r in rows); parts = {g: st.median(r[1][g] for r in rows) for g in G}
        rest = span - sum(parts.values())
        print(f'| {ab.split("ab-")[-1]} | {tree} | {span:.2f} ms | ' + ' | '.join(f'{parts[g]:.2f}' for g in G) + f' | {rest:.2f} |')
