# levattr.py <bin>: for the floor's hard edges (neighbor pairs differing by > 1/4 of the larger), which level's luma changes most.
import sys, numpy as np
a = np.fromfile(sys.argv[1], dtype=np.float32).reshape(477, 848, 4)
L = a[..., :3]; code = np.round(a[..., 3]); tot = L.sum(-1); floor = code == 4
counts = np.zeros(3, int); rows = []
for dy, dx in ((0, 1), (1, 0)):
    A = tot[:477 - dy, :848 - dx]; B = tot[dy:, dx:]
    f = floor[:477 - dy, :848 - dx] & floor[dy:, dx:]
    hard = f & (np.abs(A - B) > 0.25 * np.maximum(A, B)) & (np.maximum(A, B) > 0)
    d = np.abs(L[:477 - dy, :848 - dx] - L[dy:, dx:])
    lv = d.argmax(-1)
    for k in range(3): counts[k] += (hard & (lv == k)).sum()
    ys, xs = np.nonzero(hard)
    for y, x in zip(ys, xs):
        rows.append((y, x, dy, dx, lv[y, x], L[y, x], L[y + dy, x + dx]))
print('hard edges by level that changes most', counts)
sel = [r for r in rows if 300 <= r[0] <= 340 and 310 <= r[1] <= 400]
for r in sel[:40:2]: print(r[0], r[1], 'dir', (r[2], r[3]), 'level', r[4], np.round(r[5], 4), np.round(r[6], 4))
