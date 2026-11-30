"""RESEARCH tool code of #93, never for merge: a cell-border variant's patches in a still (floor93.py on any surface). Two dumps of the same
still (main's code A and the commit B, with the camera's rotation and field of view in the meta) and their PNG stills.
1. The change B - A of the stills' Rec. 709 luminance (levels of 255), at the G-buffer's size (848 x 477), smoothed by a
   Gaussian of sigma 6 pixels, on the pixels whose distance is the same in both dumps; or, with POINTS="x,y;x,y" (full-size
   pixels), at those points.
2. The largest brighter and the largest darker point of that change, or the given points.
3. At each point: its place in the frame (m) from the G-buffer's distance and the camera; the receiver's read per grid
   (recon90.read: the grid's weight and its contribution's luminance); and, per grid, for the cell that holds the point
   the cells in front of and behind it along its normal's main axis, the face on the normal's side: the captured area, the paint (red), the owned place's y in the cell, the face's
   direct light (red), the bounce light at the face (red), and the outgoing light (red, per unit of area).
usage: [POINTS=...] surface93.py <dump A> <dump B> <png A> <png B>"""
import sys
sys.path.insert(0, 'tools/research90')
import numpy as np, cv2, dump90 as d, gbuf90 as g
sys.argv_saved = sys.argv; sys.argv = [sys.argv[0].replace('floor93', 'recon90')]
import recon90 as r
sys.argv = sys.argv_saved
PA, PB, IA, IB = sys.argv[1:5]
lum = np.array([0.0722, 0.7152, 0.2126])  # BGR
def still(p):
    return cv2.resize(cv2.imread(p).astype(np.float64) @ lum, (g.W, g.H), interpolation=cv2.INTER_AREA)
delta = cv2.GaussianBlur(still(IB) - still(IA), (0, 0), 6)
dist, nr, _ = g.load(PA)
distB, _, _ = g.load(PB)
ng = g.octa(nr[..., 2:4]); ns = g.octa(nr[..., 0:2])
floor = (dist > 0) & (np.abs(dist - distB) < 1e-3)
meta = open(PA + '-meta.txt').read().split('\n')[1].split()
q = np.array([float(v) for v in meta[meta.index('rotation') + 1:meta.index('rotation') + 5]])
fov = float(meta[meta.index('fov') + 1])
x, y, z, w = q
R = np.array([[1 - 2 * (y * y + z * z), 2 * (x * y - z * w), 2 * (x * z + y * w)],
              [2 * (x * y + z * w), 1 - 2 * (x * x + z * z), 2 * (y * z - x * w)],
              [2 * (x * z - y * w), 2 * (y * z + x * w), 1 - 2 * (x * x + y * y)]])
camrel = (g.rays(fov) @ R.T) * dist[..., None]
import os
m = np.where(floor, delta, np.nan)
if os.environ.get('POINTS'):
    chosen = [(f'given', (int(int(p.split(',')[1]) * g.H / 720), int(int(p.split(',')[0]) * g.W / 1280))) for p in os.environ['POINTS'].split(';')]
else:
    chosen = [(name, np.unravel_index(idx, m.shape)) for name, idx in (('brighter', np.nanargmax(m)), ('darker', np.nanargmin(m)))]
for name, (py, px) in chosen:
    print(f'\n## the {name} point: pixel {px * 1280 // g.W}, {py * 720 // g.H} of 1280 x 720, change {delta[py, px]:+.2f} levels')
    for tag, P in (('A', PA), ('B', PB)):
        D = d.load(P)
        fp = camrel[py, px] - D['anchor']
        print(f'\n{tag}: point in the frame {fp[0]:.3f}, {fp[1]:.3f}, {fp[2]:.3f} m; normal {ng[py, px].round(3)}')
        parts, total = r.read(P, fp[None], ng[py, px][None], ns[py, px][None])
        print('| grid | weight | contribution: light (lum), transmission |'); print('|---|---|---|')
        for L, (wt, c) in enumerate(parts):
            print(f'| {L} | {wt[0]:.3f} | {c[0, :3] @ lum[::-1]:.4f}, {c[0, 3]:+.4f} |')
        print(f'| all | | {total[0, :3] @ lum[::-1]:.4f}, {total[0, 3]:.4f} |')
        F = r.filtered_all(P)
        # The glossy read (applyLightVolume): the specular lobes at the reflected view direction, at the same cells.
        dv = camrel[py, px] / np.linalg.norm(camrel[py, px]); n_s = ns[py, px]
        refl = dv - 2 * np.dot(dv, n_s) * n_s
        Dg = d.load(P); pos = camrel[py, px]; gl = np.array([0, 0, 0, 1.0]); rem = 1.0
        for L in range(3):
            grid = Dg['grids'][L]; wd = grid[3]; side = d.SIDES[L]
            wt = parts[L][0][0]
            if wt == 0:
                continue
            loc = np.clip((pos - grid[:3]) / wd + 0.45 * ng[py, px] - 0.5, 0, side - 1)
            base = np.floor(loc).astype(int); f = loc - base; acc = np.zeros(4)
            for i in range(8):
                cc = np.array([i % 2, (i // 2) % 2, i // 4]); ww = np.where(cc == 1, f, 1 - f).prod()
                q = np.minimum(base + cc, side - 1); idx = d.FIRST[L] + q[0] + side * (q[1] + side * q[2])
                acc += ww * r.lobes(F[:, 6:], np.array([idx]), refl[None])[0]
            gl += wt * (acc - np.array([0, 0, 0, 1.0]))
        print(f'glossy read at the reflected direction {refl.round(3)}: light (lum) {gl[:3] @ lum[::-1]:.4f}, open (scales the map\'s specular) {gl[3]:.4f}')
        words = np.fromfile(P + '-words.bin', np.uint32)
        offs = [int(v) // 4 for v in open(P + '-meta.txt').read().split('\n')[0].split()]
        place = words[offs[2]:offs[2] + d.CELLS * 6 * 4].reshape(d.CELLS * 6, 4)
        ax = int(np.argmax(np.abs(ng[py, px]))); sgn = 1 if ng[py, px][ax] > 0 else -1; face = ax * 2 + (sgn < 0)
        print(f'(main axis {"xyz"[ax]}, side {face})')
        print('| grid | cell | cell range on the axis (m) | area | paint r, gray | place on the axis in cell | light r | bounce r | outgoing r / area | read of the side: light (lum), transmission |')
        print('|---|---|---|---|---|---|---|---|---|---|')
        for L in range(3):
            grid = D['grids'][L]; side = d.SIDES[L]; wd = grid[3]
            c = np.floor((camrel[py, px] - grid[:3]) / wd).astype(int)
            for dy, label in ((sgn, 'in front'), (0, 'holds the point'), (-sgn, 'behind')):
                cc = c.copy(); cc[ax] += dy
                if np.any(cc < 0) or np.any(cc >= side):
                    continue
                k = (d.FIRST[L] + cc[0] + side * (cc[1] + side * cc[2])) * 6 + face
                area = D['capture'][k]
                y0 = grid[ax] + cc[ax] * wd - D['anchor'][ax]
                py_cell = place[k, ax] / (256.0 * max(area, 1))
                cell = d.FIRST[L] + cc[0] + side * (cc[1] + side * cc[2])
                gray = words[offs[1]:offs[1] + d.CELLS * 6 * 12].reshape(d.CELLS * 6, 3, 4)[k, 1, 3]
                print(f'| {L} | {label} | {y0:.3f} to {y0 + wd:.3f} | {area:.0f} | {D["paint"][k]:.0f}, {gray} | {py_cell:.3f} '
                      f'| {D["facelight"][k]:.1f} | {D["bounce"][k]:.2f} | {D["outgoing"][k] / max(area, 1):.3f} '
                      f'| {F[cell, face, :3] @ lum[::-1]:.4f}, {F[cell, face, 3]:.4f} |')
