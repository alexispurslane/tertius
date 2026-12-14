# rows.py <dumps> <r>: the streak's light by row, down the brightest column of each lamp (mean of 3 columns), walk frame 79
# and settled still, main and smoothed, mean over seeds and both lamps; and the total floor light of the lamp windows.
import sys, numpy as np, json
H, W = 360, 640
SEEDS = (0, 37, 101, 211, 503)
d, r = sys.argv[1], int(sys.argv[2])
def lum(p):
    a = np.nan_to_num(np.fromfile(p, dtype=np.float32).reshape(H, W, 4))
    return 0.2126 * a[..., 0] + 0.7152 * a[..., 1] + 0.0722 * a[..., 2]
cols = (196, 428)
out = {}
for v in ('main', 's'):
    for k in ('walk', 'still'):
        prof = np.zeros(50); tot = 0
        for s in SEEDS:
            a = lum(f'{d}/{v}-s{s}/r{r}/{k}.raw')
            for c in cols:
                prof += a[174:224, c - 1:c + 2].mean(1)
                tot += a[174:250, c - 45:c + 45].sum()
        out[f'{v}-{k}'] = (prof / 10).tolist()
        print(v, k, 'floor light of the windows', f'{tot / 10:.1f}')
print('row ' + ' '.join(f'{k:>11s}' for k in out))
for i in range(0, 40):
    print(f'{174 + i:3d} ' + ' '.join(f'{out[k][i]:11.4f}' for k in out))
json.dump(out, open(f'{d}/rows-r{r}.json', 'w'))
