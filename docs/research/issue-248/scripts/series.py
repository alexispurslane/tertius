# series.py <stops> <dir/prefix> <nframes>: per-frame patch means (orbit patches of patches.py) of one long take, then
# the 242 window (frames 8 to 23) and block means of settled frames.
import sys, os, numpy as np
R = '/home/alexis/.t3/worktrees/tertius/triage-248/docs/research/issue-242/scripts'
exec(open(os.path.join(R, 'lin.py')).read().split("P={")[0])
P = {'floor': (300, 380, 660, 500), 'back wall': (380, 205, 580, 280), 'ceiling': (330, 40, 630, 120)}
stops = float(sys.argv[1]); pre = sys.argv[2]; n = int(sys.argv[3])
vals = {k: [] for k in P}
for i in range(n):
    r = linear(f'{pre}-{i:06d}.png', stops)
    for k, (x0, y0, x1, y1) in P.items():
        vals[k].append((r[y0:y1, x0:x1] @ LUM).mean())
np.save(pre + '-series.npy', np.array([vals[k] for k in P]))
for k in P:
    v = np.array(vals[k])
    w = v[8:24]
    # Blocks of 40 frames from frame 40: far apart in the frame index, so their draws differ.
    blocks = [v[s:s + 40].mean() for s in range(40, n - 39, 40)]
    b = np.array(blocks)
    print(f'{k}\tframes 8-23 {w.mean():.4f} sd {w.std():.4f}\tsettled {b.mean():.4f} se {b.std(ddof=1)/np.sqrt(len(b)):.4f} '
          f'(blocks {len(b)}, block sd {b.std(ddof=1):.4f}, min {b.min():.4f}, max {b.max():.4f})\tframe sd {v[40:].std():.4f}')
