# diffmap.py <out.png> <r255>: main 5b8c739aa's still mean (left), the fix's (middle), and |fix − main| / main's floor
# mean x 50 (right), at native exposure.
import numpy as np, sys
X = '/tmp/claude-1000/-home-alexis--t3-worktrees-tertius-t3-79bae27f-e9dde9ea07f5a464/5369ec58-fe9a-43ba-b4b7-9915865e9603/scratchpad/281D2/x'
out, r = sys.argv[1], int(sys.argv[2]); w, h = 640, 360; k = 0.5331
def rgb(t):
    return np.fromfile(f'{X}/{t}/r{r}-p0-still.raw', dtype=np.float32).reshape(h, w, 4)[:, :, :3]
m, f = rgb('m5b'), rgb('fix')
def tone(a):
    a = a * k
    return np.clip(a / (1 + a), 0, 1) ** (1 / 2.2)
L = lambda a: a @ np.array([0.2126, 0.7152, 0.0722])
d = np.abs(L(f) - L(m)) / L(m)[200:].mean() * 50
d3 = np.repeat(np.clip(d, 0, 1)[:, :, None], 3, 2)
img = (np.concatenate([tone(m), tone(f), d3], 1) * 255 + 0.5).astype(np.uint8)
with open(out, 'wb') as fh:
    fh.write(f'P6 {img.shape[1]} {img.shape[0]} 255\n'.encode()); fh.write(img.tobytes())
ys, xs = np.unravel_index(np.argsort(d.ravel())[-5:], d.shape)
print('largest at', list(zip(xs.tolist(), ys.tolist())), 'share of the floor diff from rows < 260:', float(d[200:260].sum() / d[200:].sum()))
