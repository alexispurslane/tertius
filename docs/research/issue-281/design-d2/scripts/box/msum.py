# msum.py: main's doorway measures per tree and spreadSigmas, phases 0/1/2 (side edges 0 to 4).
import re, os, sys
S = sys.argv[1]
runs = [('old', 'base'), ('oldfix', 's0.375'), ('oldfix', 's1.5'), ('oldfix', 's3'), ('oldfix', 'off'), ('bal', 'base'), ('balfix', 'off'), ('balfix', 's0.375'), ('balfix', 's1.5'), ('balfix', 's3')]
keys = [('walk 0.1', r'walk at roughness 0\.10: side edge ([\d.]+)'), ('halo 0.1', r'walk at roughness 0\.10: side edge [\d.]+ px, path trace 3\.7; lamps. halo (\d+)'),
        ('still 0.1', r'still at roughness 0\.10: side edge ([\d.]+)'), ('walk 0.2', r'walk at roughness 0\.20: side edge ([\d.]+)'),
        ('still shards 0.2', r'still dark shard pixels (\d+) at roughness 0\.20'), ('walk shards 0.2', r'^dark shard pixels (\d+) at roughness 0\.20'),
        ('trail', r'trail on the dark floor ([\d.]+)'), ('mottle 0.2', r'fringe mottle ([\d.]+) at roughness 0\.20'),
        ('mottle 0.1', r'fringe mottle ([\d.]+) at roughness 0\.10'), ('door lag', r'doorway edge lag ([\d.]+)'), ('foot', r'doorway foot grain ([\d.]+)'),
        ('grain 0.2', r'grain off the edges ([\d.]+) at roughness 0\.20')]
print('| tree | sigmas | ' + ' | '.join(k for k, _ in keys) + ' | failed |')
print('|' + '---|' * (len(keys) + 3))
for tree, s in runs:
    vals = {k: [] for k, _ in keys}; failed = []
    for p in range(5):
        f = f'{S}/rep-mf-{tree}-{s}-p{p}.txt' if p < 3 else f'{S}/rep-mfe-{tree}-{s}-p{p}.txt'
        if not os.path.exists(f): continue
        t = open(f).read()
        for k, rx in keys:
            m = re.search(rx, t, re.M)
            if m: vals[k].append(m.group(1))
        failed += [re.sub(r'.*\.(\w+)\(.*?(\d+).*', r'\1(\2)', l.strip()).replace('ASmoothFloors', '').replace('AGlossyFloors', '')[:40] for l in t.splitlines() if '[FAIL]' in l and p < 3]
    print(f'| {tree} | {s} | ' + ' | '.join('/'.join(v) for v in vals.values()) + ' | ' + ', '.join(sorted(set(failed))) + ' |')
