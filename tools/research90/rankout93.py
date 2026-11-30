"""RESEARCH tool code of #93, never for merge: the cell faces whose outgoing light (source red after the outgoing pass,
area x radiance) changes most between two dumps, matched in world cells, per grid. Prints the top faces: grid, the
cell's center in the frame of dump B (m), the side, the outgoing light in A and in B.
usage: rankout93.py <dump A> <dump B> [top]"""
import sys
sys.path.insert(0, 'tools/research90')
import numpy as np, dump90 as d

def load(P):
    D = d.load(P); words = np.fromfile(P + '-words.bin', np.uint32)
    offs = [int(v) // 4 for v in open(P + '-meta.txt').read().split('\n')[0].split()]
    surf = words[offs[1]:offs[1] + d.CELLS * 6 * 12].reshape(d.CELLS * 6, 3, 4)
    src = np.where(surf[:, 0, 3].view(np.int32) > 0, surf[:, 2, 0].view(np.float32), 0)
    return D, src
A, sa = load(sys.argv[1]); B, sb = load(sys.argv[2]); top = int(sys.argv[3]) if len(sys.argv) > 3 else 8
print('| grid | cell center in B (m) | side | outgoing A | outgoing B |')
print('|---|---|---|---|---|')
for level in range(3):
    ca, _ = d.world_cells(A, level); cb, cent = d.world_cells(B, level)
    ia = {tuple(c): i for i, c in enumerate(ca)}
    rows = []
    for j, c in enumerate(cb):
        i = ia.get(tuple(c))
        if i is None:
            continue
        for s in range(6):
            a = sa[(d.FIRST[level] + i) * 6 + s]; b = sb[(d.FIRST[level] + j) * 6 + s]
            rows.append((abs(b - a), level, cent[j], s, a, b))
    for r in sorted(rows, key=lambda r: -r[0])[:top]:
        print(f'| {r[1]} | {r[2][0]:.2f}, {r[2][1]:.2f}, {r[2][2]:.2f} | {r[3]} | {r[4]:.0f} | {r[5]:.0f} |')
