"""RESEARCH tool code of #93, never for merge: every cell face's where-sums (form A1, LightGrid.surfaceWhere) between
consecutive dumps, matched in world cells, so that a snap cancels. Per frame and grid: the faces with where-area in
both frames, how many of them differ in any where-word, and, for the cells that differ, how many lie in the grid's
outermost cell layer (where a coarser hand-over or the grid's edge can cut a surface). With --show, the differing faces.
usage: allwhere93.py <dumps> <first shown> <last shown> [--show]"""
import sys
sys.path.insert(0, 'tools/research90')
import numpy as np, dump90 as d

def faces(sh):
    P = f'{sys.argv[1]}/volume-{sh}'
    D = d.load(P); words = np.fromfile(P + '-words.bin', np.uint32)
    offs = [int(v) // 4 for v in open(P + '-meta.txt').read().split('\n')[0].split()]
    where = words[offs[2]:offs[2] + d.CELLS * 6 * 8].reshape(d.CELLS * 6, 8)
    out = []
    for level in range(3):
        cells, _ = d.world_cells(D, level)
        side = d.SIDES[level]
        i = np.arange(side ** 3); c = np.stack([i % side, (i // side) % side, i // side // side], 1)
        edge = np.any((c == 0) | (c == side - 1), 1)
        m = {}
        for j in range(side ** 3):
            for s in range(6):
                w = where[(d.FIRST[level] + j) * 6 + s]
                if w[3]:
                    m[(tuple(cells[j]), s)] = (tuple(w[:7]), edge[j])
        out.append(m)
    return out

show = '--show' in sys.argv
prev = faces(int(sys.argv[2]))
for sh in range(int(sys.argv[2]) + 1, int(sys.argv[3]) + 1):
    cur = faces(sh)
    parts = []
    for level in range(3):
        a, b = prev[level], cur[level]
        both = [k for k in b if k in a]
        diff = [k for k in both if a[k][0] != b[k][0]]
        inner = [k for k in diff if not a[k][1] and not b[k][1]]
        def shift(k):
            wa, wb = np.array(a[k][0], np.int64), np.array(b[k][0], np.int64)
            pa, pb = wa[:3] / (256.0 * wa[3]), wb[:3] / (256.0 * wb[3])
            return np.abs(pb - pa).max(), wb[3] != wa[3]
        big = [k for k in diff if shift(k)[0] > 1e-3]
        area = [k for k in diff if shift(k)[1]]
        parts.append(f'grid {level}: {len(both)} faces, {len(diff)} differ ({len(inner)} inside the outer layer), '
                     f'{len(area)} in area, {len(big)} by more than 1/1000 cell ({sum(1 for k in big if k in inner)} inside)')
        if '--big' in sys.argv:
            for k in big:
                print('   ', sh - 1, level, k, 'edge' if k not in inner else 'inside', a[k][0][3], '->', b[k][0][3], f'shift {shift(k)[0]:.4f}')
        if show:
            for k in inner[:8]:
                print('   ', level, k, a[k][0], '->', b[k][0])
    print(sh - 1, '|', ' | '.join(parts))
    prev = cur
