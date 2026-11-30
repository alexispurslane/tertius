"""RESEARCH tool code of #93, never for merge: one cell face of a coarser grid over a range of dumps of an A2 tree (three
words per face in SurfacePlaces: owned, plain and plainNormal) or of main (the owned place alone), as the shading and outgoing passes saw it. The dump holds
the records after the restriction, which adds each finer child's record at the weight 0.25 * its share; the tool takes
those parts off the area, the paint and the outgoing light, as face93.py does. A coarser grid's plain words are not
restricted, so they are the lasting surface's (volume.glsl lastingSums). Per frame: the face's own owned area, its
lasting area, which sums placed it (lasting, or owned where it has no lasting area), the point in the frame (m), the
face's light (faceLight.total red), its own paint (color red) and its own outgoing light (source red, area x radiance)
and n.l toward the corridor's lamps.
usage: face93a2.py <dumps> <first shown> <last shown> <level> <cell center x,y,z in the frame> <side>"""
import sys
sys.path.insert(0, 'tools/research90')
import numpy as np, dump90 as d

dumps, first, last, level = sys.argv[1], int(sys.argv[2]), int(sys.argv[3]), int(sys.argv[4])
target = np.array([float(v) for v in sys.argv[5].split(',')]); side_k = int(sys.argv[6])
LAMPS = {'160': (2.89, 1.25, -5.0), '166': (0, 1.93, -10.65), '165': (0, 3.04, -5.6)}
print('| frame | owned area | lasting area | placed by | point in the frame (m) | light r | own paint r | own outgoing r | n.l 160 166 165 |')
print('|---|---|---|---|---|---|---|---|---|')
for sh in range(first, last + 1):
    P = f'{dumps}/volume-{sh}'
    D = d.load(P); words = np.fromfile(P + '-words.bin', np.uint32)
    offs = [int(v) // 4 for v in open(P + '-meta.txt').read().split('\n')[0].split()]
    stride = (offs[3] - offs[2]) // (d.CELLS * 6)
    assert stride in (4, 12), f'{stride} words per face between the records and the light'
    surf = words[offs[1]:offs[1] + d.CELLS * 6 * 12].reshape(d.CELLS * 6, 3, 4)
    places = words[offs[2]:offs[2] + d.CELLS * 6 * stride].reshape(d.CELLS * 6, stride // 4, 4)
    if stride == 4:  # main: the owned place only
        places = np.concatenate([places, np.zeros((d.CELLS * 6, 2, 4), np.uint32)], 1)
    fl = words[offs[3]:offs[3] + d.CELLS * 6 * 8].view(np.float32).reshape(d.CELLS * 6, 8)
    side = d.SIDES[level]; cells, cent = d.world_cells(D, level); g = D['grids'][level]
    hit = np.where(np.all(np.abs(cent - target) < 1e-6, 1))[0]
    if not len(hit):
        print(f'| {sh - 1} | not in the grid |')
        continue
    j = hit[0]; k = (d.FIRST[level] + j) * 6 + side_k
    area_after = surf[k, 0].view(np.int32).astype(float)
    color_after = surf[k, 1].astype(float)
    source_after = surf[k, 2, :3].view(np.float32).astype(float)
    fs = d.SIDES[level - 1]; fg = D['grids'][level - 1]
    c = np.array([j % side, (j // side) % side, j // side // side])
    first_child = 2 * c + np.round((g[:3] - fg[:3]) / fg[3]).astype(int)
    part_area = np.zeros(4); part_color = np.zeros(4); part_source = np.zeros(3)
    for i in range(8):
        q = first_child + np.array([i & 1, (i >> 1) & 1, i >> 2])
        if np.any(q < 0) or np.any(q >= fs):
            continue
        share = np.clip(0.5 * fs - np.abs((q + 0.5) + fg[:3] / fg[3]).max(), 0, 1)
        if share == 0:
            continue
        idx = (d.FIRST[level - 1] + q[0] + fs * (q[1] + fs * q[2])) * 6 + side_k
        part_area += 0.25 * share * surf[idx, 0].view(np.int32).astype(float)
        part_color += 0.25 * share * surf[idx, 1].astype(float)
        if surf[idx, 0].view(np.int32)[3] > 0:
            part_source += 0.25 * share * surf[idx, 2, :3].view(np.float32).astype(float)
    own = area_after - np.round(part_area)
    plain = places[k, 1].astype(float); plain_n = places[k, 2].view(np.int32).astype(float)
    if plain[3] > 0:
        loc, nsum, by = plain[:3] / (256.0 * plain[3]), plain_n[:3], 'lasting'
    else:
        loc, nsum, by = places[k, 0, :3].astype(float) / (256.0 * max(own[3], 1)), own[:3], 'owned'
    n = nsum / np.linalg.norm(nsum)
    pos = g[:3] + (c + loc) * g[3] + 0.05 * n
    fp = pos - D['anchor']
    nl = ' '.join(f'{np.dot(n, (np.array(l) - fp) / np.linalg.norm(np.array(l) - fp)):+.3f}' for l in LAMPS.values())
    print(f'| {sh - 1} | {int(own[3])} | {int(plain[3])} | {by} | {fp[0]:.3f}, {fp[1]:.3f}, {fp[2]:.3f} | {fl[k, 0]:.1f} '
          f'| {color_after[0] - part_color[0]:.0f} | {source_after[0] - part_source[0]:.0f} | {nl} |')
