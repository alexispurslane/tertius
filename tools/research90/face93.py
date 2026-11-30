"""RESEARCH tool code of #93, never for merge: one cell face of a grid over a range of dumps, as the shading pass saw it.
The dump holds the records after the restriction (volume_restrict.comp), which adds each finer child's record at the
weight 0.25 * its share; this tool takes those parts off again, so the area, the mean normal and the sample point (the
area-weighted place, 5 cm off along the normal: volume_shade.frag faceLightAt) are the shading pass's. Per frame: the
face's own captured area, the children's part, the per-face light, the point in the frame (m) and n.l toward lamps.
usage: face93.py <dumps> <first shown> <last shown> <level> <cell center x,y,z in the frame> <side>"""
import sys
sys.path.insert(0, 'tools/research90')
import numpy as np, dump90 as d
dumps, first, last, level = sys.argv[1], int(sys.argv[2]), int(sys.argv[3]), int(sys.argv[4])
target = np.array([float(v) for v in sys.argv[5].split(',')]); side_k = int(sys.argv[6])
LAMPS = {'160 (right wall lamp)': (2.89, 1.25, -5.0), '166 (end lamp)': (0, 1.93, -10.65), '165 (ceiling)': (0, 3.04, -5.6)}
for sh in range(first, last + 1):
    P = f'{dumps}/volume-{sh}'
    D = d.load(P); words = np.fromfile(P + '-words.bin', np.uint32)
    offs = [int(v) // 4 for v in open(P + '-meta.txt').read().split('\n')[0].split()]
    surf = words[offs[1]:offs[1] + d.CELLS * 6 * 12].reshape(d.CELLS * 6, 3, 4)
    place = words[offs[2]:offs[2] + d.CELLS * 6 * 4].reshape(d.CELLS * 6, 4)
    fl = words[offs[3]:offs[3] + d.CELLS * 6 * 8].view(np.float32).reshape(d.CELLS * 6, 8)
    side = d.SIDES[level]; cells, cent = d.world_cells(D, level); g = D['grids'][level]
    hit = np.where(np.all(np.abs(cent - target) < 1e-6, 1))[0]
    if not len(hit):
        continue
    j = hit[0]; k = (d.FIRST[level] + j) * 6 + side_k
    after = surf[k, 0].view(np.int32).astype(float)
    # the children's part (the restriction), from the finer level's records
    fs = d.SIDES[level - 1]; fg = D['grids'][level - 1]
    c = np.array([j % side, (j // side) % side, j // side // side])
    first_child = 2 * c + np.round((g[:3] - fg[:3]) / fg[3]).astype(int)
    part = np.zeros(4)
    for i in range(8):
        q = first_child + np.array([i & 1, (i >> 1) & 1, i >> 2])
        if np.any(q < 0) or np.any(q >= fs):
            continue
        share = np.clip(0.5 * fs - np.abs((q + 0.5) + fg[:3] / fg[3]).max(), 0, 1)
        if share == 0:
            continue
        idx = d.FIRST[level - 1] + q[0] + fs * (q[1] + fs * q[2])
        part += 0.25 * share * surf[idx * 6 + side_k, 0].view(np.int32).astype(float)
    own = after - np.round(part)
    area = own[3]; n = own[:3] / np.linalg.norm(own[:3])
    loc = c + place[k, :3] / (256.0 * max(area, 1))
    pos = g[:3] + loc * g[3] + 0.05 * n
    fp = pos - D['anchor']
    nl = ' '.join(f'{name} {np.dot(n, (np.array(l) - fp) / np.linalg.norm(np.array(l) - fp)):+.3f}' for name, l in LAMPS.items())
    print(f'| {sh - 1} | {int(area)} | {int(part[3])} | {fl[k, 0]:.1f} | {fp[0]:.3f}, {fp[1]:.3f}, {fp[2]:.3f} | {n[0]:.3f}, {n[1]:.3f}, {n[2]:.3f} | {nl} |')
