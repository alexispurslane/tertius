"""RESEARCH tool code of #93, never for merge: one 1 m cell over a range of dumps: per side, its own captured area and
red paint (the 1 m grid's capture at the weight `kept`) and the part that the restriction adds from its 0.5 m children
(each child's record at 0.25 * its share), so that a surface handed from one grid to the other shows as a move between
the two columns. Also the camera-relative center of the cell (m).
usage: split93.py <dumps> <first shown> <last shown> <cell center x,y,z in the frame> [sides]"""
import sys
sys.path.insert(0, 'tools/research90')
import numpy as np, dump90 as d

dumps, first, last = sys.argv[1], int(sys.argv[2]), int(sys.argv[3])
target = np.array([float(v) for v in sys.argv[4].split(',')])
sides = [int(v) for v in (sys.argv[5] if len(sys.argv) > 5 else '0,1,2,3,4,5').split(',')]
level = 2
print('| frame | cell center from the camera (m) | side | own area | own paint r | children area | children paint r |')
print('|---|---|---|---|---|---|---|')
for sh in range(first, last + 1):
    P = f'{dumps}/volume-{sh}'
    D = d.load(P); words = np.fromfile(P + '-words.bin', np.uint32)
    offs = [int(v) // 4 for v in open(P + '-meta.txt').read().split('\n')[0].split()]
    surf = words[offs[1]:offs[1] + d.CELLS * 6 * 12].reshape(d.CELLS * 6, 3, 4)
    side = d.SIDES[level]; _, cent = d.world_cells(D, level); g = D['grids'][level]
    j = np.where(np.all(np.abs(cent - target) < 1e-6, 1))[0][0]
    c = np.array([j % side, (j // side) % side, j // side // side])
    fs = d.SIDES[level - 1]; fg = D['grids'][level - 1]
    first_child = 2 * c + np.round((g[:3] - fg[:3]) / fg[3]).astype(int)
    rel = g[:3] + (c + 0.5) * g[3]
    for s_k in sides:
        k = (d.FIRST[level] + j) * 6 + s_k
        pa = 0.0; pc = 0.0
        for i in range(8):
            q = first_child + np.array([i & 1, (i >> 1) & 1, i >> 2])
            if np.any(q < 0) or np.any(q >= fs):
                continue
            share = np.clip(0.5 * fs - np.abs((q + 0.5) + fg[:3] / fg[3]).max(), 0, 1)
            idx = (d.FIRST[level - 1] + q[0] + fs * (q[1] + fs * q[2])) * 6 + s_k
            pa += 0.25 * share * surf[idx, 0].view(np.int32)[3]; pc += 0.25 * share * surf[idx, 1, 0]
        own_a = surf[k, 0].view(np.int32)[3] - round(pa); own_c = float(surf[k, 1, 0]) - pc
        print(f'| {sh - 1} | {rel[0]:.2f}, {rel[1]:.2f}, {rel[2]:.2f} | {s_k} | {own_a:.0f} | {own_c:.0f} | {pa:.0f} | {pc:.0f} |')
