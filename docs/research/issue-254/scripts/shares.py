# Research code (#254). shares.py <ab_run out folder> [tree]: the share table of one tree's runs. For each pass, the
# median over the runs of its median ms, and its share of the GPU frame span without the `capture` pass (the headless
# readback, which a window does not do), largest first. The passes' sum differs from the span by the gaps between them.
import json, statistics, sys
from pathlib import Path
folder = Path(sys.argv[1]); tree = sys.argv[2] if len(sys.argv) > 2 else None
runs = sorted((folder / 'out').glob(f'{tree or "*"}/run-*/gpu-timings.json'))
passes, spans = {}, []
for path in runs:
    t = json.loads(path.read_text())
    ms = {e['pass']: e['medianMs'] for e in t['passes']}
    spans.append(t['frame']['medianMs'] - ms.get('capture', 0.0))
    for name, value in ms.items():
        passes.setdefault(name, []).append(value)
span = statistics.median(spans)
rows = sorted(((name, statistics.median(v)) for name, v in passes.items() if name != 'capture'), key=lambda r: -r[1])
print(f'{len(runs)} runs, frame span without capture: median {span:.3f} ms (runs {min(spans):.3f} to {max(spans):.3f})')
print('| Pass | ms | Share |')
print('|---|---:|---:|')
for name, value in rows:
    print(f'| {name} | {value:.3f} | {100 * value / span:.1f}% |')
print(f'| sum of the passes | {sum(v for _, v in rows):.3f} | {100 * sum(v for _, v in rows) / span:.1f}% |')
