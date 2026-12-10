import sys, os, numpy as np; sys.path.insert(0, os.getcwd())
sys.argv = ['turn.py', 'w30', '3']
exec(open('turn.py').read().split('ROWS=dict(')[0])
S = os.environ['S']; LUMv = np.array([.2126, .7152, .0722])
PA, P = parts(3); B = borders(PA, P)
w = np.fromfile(f'{S}/p205d/dump/k3/places-023.bin', '<u4'); o = 4 + 18 ** 3 + 6 * 324; FC = 6 * 324 * 16
tg = w[o + FC * 9 * 2:o + 2 * FC * 9 * 2].view('<f2').astype(float).reshape(6, 324, 16, 9, 4)
gmap = {0: 0, 1: 1, 2: 2, 3: 3, 4: 4, 5: 5, 6: 7, 7: 8}
print('d14, places on the low-z face (x, y): exact | GPU read, for the study parts 0..7 (GPU parts 0-5, 7, 8)')
for y in (6, 7, 8, 9, 10):
    for x in (8, 9, 10, 11):
        ex = [B[14, p][(x + 1) + 20 * ((y + 1))] for p in range(len(P[14]))]
        gp = [tg[4, x + 18 * y, 14, gmap[p], :3] @ LUMv for p in range(len(P[14]))]
        print(f' ({x:2d},{y:2d}) exact', ' '.join(f'{v:5.1f}' for v in ex), ' | GPU', ' '.join(f'{v:5.1f}' for v in gp))
