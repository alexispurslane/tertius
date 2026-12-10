# border14.py: d14's whole-cone border light on the box's low-z face (the face toward the opening), place by place: the
# study's exact (tracer) light against the GPU's read (farPlaces.targets of the frozen w30 dump at k = 1).
import sys, os, numpy as np; sys.path.insert(0, os.getcwd())
sys.argv = ['turn.py', 'w30', '1']
exec(open('turn.py').read().split('def frame(a)')[0])
S = os.environ['S']; LUMv = np.array([.2126, .7152, .0722])
Bw = np.zeros(8000); s = D == 14; Bw[I[s]] = X[s].mean(1)
w = np.fromfile(f'{S}/p205d/dump/k1/places-023.bin', '<u4'); ring = w[:3].astype(int)
o = 4 + 18 ** 3 + 6 * 324; FC = 6 * 324 * 16
tg = w[o + FC * 9 * 2:o + 2 * FC * 9 * 2].view('<f2').astype(float).reshape(6, 324, 16, 9, 4)
cpu = np.zeros((18, 18)); gpu = np.zeros((18, 18)); wt = np.zeros((18, 18))
for y in range(18):
    for x in range(18):
        cpu[y, x] = Bw[(x + 1) + 20 * ((y + 1) + 20 * 0)]
        rx, ry = (x + ring[0]) % 18, (y + ring[1]) % 18
        t = tg[4, rx + 18 * ry, 14, 0]; gpu[y, x] = t[:3] @ LUMv; wt[y, x] = t[3]
print('ring', ring)
print('CPU exact, rows y (bottom 0 to top 17), x across:'); print(np.round(cpu, 1))
print('GPU read:'); print(np.round(gpu, 1))
print('sum CPU', cpu.sum().round(1), ' sum GPU', gpu.sum().round(1), ' places where the GPU reads 0 and the CPU > 1:', int(((gpu == 0) & (cpu > 1)).sum()), ' GPU lines weight 0:', int((wt == 0).sum()))
