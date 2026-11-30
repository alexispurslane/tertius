"""RESEARCH tool code of #93 (hook 2), never for merge: the movers' sample of one coarser face, per dump: its place in
the frame (m), the length of the movers' area-weighted mean normal (1 = all fragments face one way, 0 = they cancel),
and the same for the four quadrants and for the paint-weighted place.
usage: mover93.py <dumps> <first shown> <last shown> <level> <cell center x,y,z in the frame> <side>"""
import sys
sys.path.insert(0, 'tools/research90')
import numpy as np, dump90 as d
dumps, first, last, level = sys.argv[1], int(sys.argv[2]), int(sys.argv[3]), int(sys.argv[4])
target = np.array([float(v) for v in sys.argv[5].split(',')]); side_k = int(sys.argv[6])
for sh in range(first, last + 1):
    P = f'{dumps}/volume-{sh}'
    D = d.load(P); words = np.fromfile(P + '-words.bin', np.uint32)
    offs = [int(v) // 4 for v in open(P + '-meta.txt').read().split('\n')[0].split()]
    places = words[offs[2]:offs[3]].reshape(d.CELLS * 6, 16, 4)
    side = d.SIDES[level]; cells, cent = d.world_cells(D, level); g = D['grids'][level]
    j = np.where(np.all(np.abs(cent - target) < 1e-6, 1))[0][0]; k = (d.FIRST[level] + j) * 6 + side_k
    c = np.array([j % side, (j // side) % side, j // side // side])
    out = []
    for name, pi, ni in (('mover', 3, 4), ('paint', 6, 7), ('q1', 9, 13), ('q2', 10, 14)):
        p = places[k, pi].astype(float); n = places[k, ni].view(np.int32).astype(float)[:3]
        if p[3] == 0:
            out.append(f'{name} -'); continue
        loc = p[:3] / (256.0 * p[3])
        pos = g[:3] + (c + loc) * g[3] - D['anchor']
        out.append(f'{name} at {pos[0]:.3f} {pos[1]:.3f} {pos[2]:.3f} |n| {np.linalg.norm(n) / p[3]:.2f} n {" ".join(f"{v:+.2f}" for v in n / max(np.linalg.norm(n), 1e-9))}')
    print(sh - 1, ' | '.join(out))
