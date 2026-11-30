"""RESEARCH tool code of #93, never for merge: one cell face over a range of dumps of a tree built with form A1, where
each face has where-sums (LightGrid.surfaceWhere: the place sums and the plain area in one uvec4, the normal sums in an
ivec4) apart from its owned sums (the SurfaceBucket). Per frame it prints the where-words exactly as stored, the face's
owned area before the restriction (as face93.py takes the children's part off), the sample point of the shading pass in
the frame (m), and the face's light (faceLight.total rgb) with the red's float bits. At the end it says, per column,
how many different values the frames hold.
usage: where93.py <dumps> <first shown> <last shown> <level> <cell center x,y,z in the frame> <side>"""
import sys
sys.path.insert(0, 'tools/research90')
import numpy as np, dump90 as d

dumps, first, last, level = sys.argv[1], int(sys.argv[2]), int(sys.argv[3]), int(sys.argv[4])
target = np.array([float(v) for v in sys.argv[5].split(',')]); side_k = int(sys.argv[6])
rows = []
print('| frame | where place x y z | where area | where normal x y z | owned area | point in the frame (m) | light r g b | red bits |')
print('|---|---|---|---|---|---|---|---|')
for sh in range(first, last + 1):
    P = f'{dumps}/volume-{sh}'
    D = d.load(P); words = np.fromfile(P + '-words.bin', np.uint32)
    offs = [int(v) // 4 for v in open(P + '-meta.txt').read().split('\n')[0].split()]
    stride = (offs[3] - offs[2]) // (d.CELLS * 6)
    assert stride == 8, f'not an A1 dump: {stride} words per face between the records and the light'
    surf = words[offs[1]:offs[1] + d.CELLS * 6 * 12].reshape(d.CELLS * 6, 3, 4)
    where = words[offs[2]:offs[2] + d.CELLS * 6 * 8].reshape(d.CELLS * 6, 8)
    fl = words[offs[3]:offs[3] + d.CELLS * 6 * 8].reshape(d.CELLS * 6, 8)
    side = d.SIDES[level]; cells, cent = d.world_cells(D, level); g = D['grids'][level]
    hit = np.where(np.all(np.abs(cent - target) < 1e-6, 1))[0]
    if not len(hit):
        print(f'| {sh - 1} | not in the grid |')
        continue
    j = hit[0]; k = (d.FIRST[level] + j) * 6 + side_k
    c = np.array([j % side, (j // side) % side, j // side // side])
    after = surf[k, 0].view(np.int32).astype(float)
    part = np.zeros(4)
    if level > 0:
        fs = d.SIDES[level - 1]; fg = D['grids'][level - 1]
        first_child = 2 * c + np.round((g[:3] - fg[:3]) / fg[3]).astype(int)
        for i in range(8):
            q = first_child + np.array([i & 1, (i >> 1) & 1, i >> 2])
            if np.any(q < 0) or np.any(q >= fs):
                continue
            share = np.clip(0.5 * fs - np.abs((q + 0.5) + fg[:3] / fg[3]).max(), 0, 1)
            if share == 0:
                continue
            idx = d.FIRST[level - 1] + q[0] + fs * (q[1] + fs * q[2])
            part += 0.25 * share * surf[idx * 6 + side_k, 0].view(np.int32).astype(float)
    owned = after[3] - np.round(part[3])
    place = where[k, :4].astype(np.int64)
    normal = where[k, 4:7].view(np.int32).astype(np.int64)
    n = normal / np.linalg.norm(normal) if np.any(normal) else np.zeros(3)
    loc = c + place[:3] / (256.0 * max(place[3], 1))
    point = g[:3] + loc * g[3] + 0.05 * n - D['anchor']
    light = fl[k, :3].view(np.float32)
    rows.append((tuple(place[:3]), int(place[3]), tuple(normal), tuple(np.round(point, 6)), tuple(light), int(fl[k, 0])))
    print(f'| {sh - 1} | {place[0]} {place[1]} {place[2]} | {place[3]} | {normal[0]} {normal[1]} {normal[2]} | {int(owned)} | '
          f'{point[0]:.6f}, {point[1]:.6f}, {point[2]:.6f} | {light[0]:.4f} {light[1]:.4f} {light[2]:.4f} | {fl[k, 0]:08x} |')
names = ['where place', 'where area', 'where normal', 'point (to 1 um)', 'light rgb', 'red bits']
print()
for i, name in enumerate(names):
    print(f'{name}: {len(set(r[i] for r in rows))} different values over {len(rows)} frames')
