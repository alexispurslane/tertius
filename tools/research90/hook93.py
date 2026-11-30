"""RESEARCH tool code of #93 (hook 2), never for merge: one coarser face over a range of dumps of the hook-2 tree.
Per frame: the face's own paint (owned weight, children taken off), split into the movers' part (moverColor) and the
lasting part (the rest); the light at the lasting place (faceLight, A2's sample), at the movers' plain place, at the
paint-weighted place of all surfaces and at the four quadrant places, each with its top lamps (index, unshadowed red,
visibility). Then the face's own sent light red under each model:
  A2    = own paint x lasting light
  P     = own paint x (the quadrants' light, mean weighted by each quadrant's plain area)
  P'    = own paint x light at the paint-weighted place
  truth = lasting paint x lasting light + mover paint x mover light (two samples, one per group)
usage: hook93.py <dumps> <first shown> <last shown> <level> <cell center x,y,z in the frame> <side> [json out]"""
import sys, json
sys.path.insert(0, 'tools/research90')
import numpy as np, dump90 as d

R = 64.0  # ReflectanceScale
dumps, first, last, level = sys.argv[1], int(sys.argv[2]), int(sys.argv[3]), int(sys.argv[4])
target = np.array([float(v) for v in sys.argv[5].split(',')]); side_k = int(sys.argv[6])
rows = []


def sent(color, total, gray):
    return (color[0] * total[0] + color[3] * gray[0]) / R


def lamps(v):
    return [(int(e[0]), round(float(e[1]), 2), round(float(e[2]), 3)) for e in v if e[0] >= 0]


for sh in range(first, last + 1):
    P = f'{dumps}/volume-{sh}'
    D = d.load(P); words = np.fromfile(P + '-words.bin', np.uint32)
    offs = [int(v) // 4 for v in open(P + '-meta.txt').read().split('\n')[0].split()]
    assert (offs[3] - offs[2]) == d.CELLS * 6 * 64
    surf = words[offs[1]:offs[1] + d.CELLS * 6 * 12].reshape(d.CELLS * 6, 3, 4)
    places = words[offs[2]:offs[3]].reshape(d.CELLS * 6, 16, 4)
    fl = words[offs[3]:offs[3] + d.CELLS * 6 * 8].view(np.float32).reshape(d.CELLS * 6, 2, 4)
    rs = offs[6] + d.CELLS * 12 * 4
    research = words[rs:rs + d.CELLS * 6 * 132].view(np.float32).reshape(d.CELLS * 6, 33, 4).astype(float)
    side = d.SIDES[level]; cells, cent = d.world_cells(D, level); g = D['grids'][level]
    hit = np.where(np.all(np.abs(cent - target) < 1e-6, 1))[0]
    if not len(hit):
        rows.append({'frame': sh - 1, 'missing': True}); continue
    j = hit[0]; k = (d.FIRST[level] + j) * 6 + side_k
    color_after = surf[k, 1].astype(float)
    fs = d.SIDES[level - 1]; fg = D['grids'][level - 1]
    c = np.array([j % side, (j // side) % side, j // side // side])
    first_child = 2 * c + np.round((g[:3] - fg[:3]) / fg[3]).astype(int)
    part_color = np.zeros(4)
    for i in range(8):
        q = first_child + np.array([i & 1, (i >> 1) & 1, i >> 2])
        if np.any(q < 0) or np.any(q >= fs):
            continue
        share = np.clip(0.5 * fs - np.abs((q + 0.5) + fg[:3] / fg[3]).max(), 0, 1)
        if share == 0:
            continue
        idx = (d.FIRST[level - 1] + q[0] + fs * (q[1] + fs * q[2])) * 6 + side_k
        part_color += 0.25 * share * surf[idx, 1].astype(float)
    own = np.round(color_after - part_color)
    mover = places[k, 5].astype(float)
    lasting = own - mover
    r = research[k]
    lt, lg = fl[k, 0], fl[k, 1]
    mt, mg = r[3], r[4]
    pt, pg = r[8], r[9]
    qa = places[k, 8:12, 3].astype(float)
    qt = r[13:17, 0]; qg = r[17:21, 0]
    ok = qa > 0
    p_total = np.dot(qa[ok], qt[ok]) / qa[ok].sum(); p_gray = np.dot(qa[ok], qg[ok]) / qa[ok].sum()
    mover_ok = mover[3] + mover[0] > 0 and mt[0] >= 0
    truth = sent(lasting, lt, lg) + (sent(mover, mt, mg) if mover_ok else 0.0)
    rows.append({
        'frame': sh - 1, 'own': own.tolist(), 'mover': mover.tolist(), 'mover_plain_area': int(places[k, 3, 3]),
        'quad_area': qa.tolist(),
        'light': {'lasting': [float(lt[0]), float(lg[0])], 'mover': [float(mt[0]), float(mg[0])],
                  'paint': [float(pt[0]), float(pg[0])], 'quads': [[float(a), float(b)] for a, b in zip(qt, qg)],
                  'p': [float(p_total), float(p_gray)]},
        'lamps': {'lasting': lamps(r[0:3]), 'mover': lamps(r[5:8]), 'paint': lamps(r[10:13]),
                  'quads': [lamps(r[21 + 3 * q:24 + 3 * q]) for q in range(4)]},
        'sent': {'A2': sent(own, lt, lg), 'P': sent(own, [p_total], [p_gray]), "P'": sent(own, pt, pg),
                 'truth': truth},
    })
if len(sys.argv) > 7:
    json.dump(rows, open(sys.argv[7], 'w'), indent=1)
for row in rows:
    if row.get('missing'):
        print(row['frame'], 'missing'); continue
    s = row['sent']; L = row['light']
    print(f"{row['frame']}: own r {row['own'][0]:.0f} w {row['own'][3]:.0f} | mover r {row['mover'][0]:.0f} w {row['mover'][3]:.0f} "
          f"(plain area {row['mover_plain_area']}) | light lasting {L['lasting'][0]:.1f} mover {L['mover'][0]:.1f} "
          f"paint {L['paint'][0]:.1f} quads {' '.join(f'{q[0]:.1f}' for q in L['quads'])} (areas {' '.join(f'{a:.0f}' for a in row['quad_area'])}) "
          f"| sent A2 {s['A2']:.0f} P {s['P']:.0f} P' {s[chr(80) + chr(39)]:.0f} truth {s['truth']:.0f}")
    print('   lamps', row['lamps'])
