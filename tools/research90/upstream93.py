"""RESEARCH tool code of #93, never for merge: follows the light volume's transport upstream between two dumps, matched in
world cells. Per cell and sweep direction of one grid, from the field after the last bounce's sweep (volume_sweep.comp):
  incoming   the stored incoming light (low halves), luminance of rgb
  outgoing   the stored outgoing light (high halves)
  taps       the incoming light that the four taps of the upstream cells' outgoing light give, with no wall dropping any
             (sweepTap), where every tap lies inside the grid
  dropped    taps - incoming: the light that the layer rule (WallAcross) dropped
  own        outgoing - incoming * (outgoing.a / incoming.a): the cell's own source (transfer.rgb), where its share is 1
Mode `rank`: the cells and directions whose own source or dropped light changes most from dump A to dump B.
Mode `trace`: from the cells of a box, the directions whose incoming light changes most, then upstream along each one's
heaviest tap, cell by cell, the change of each quantity.
usage: upstream93.py <dump A> <dump B> <level> rank | trace <box x0 x1 y0 y1 z0 z1 (m, in the frame)> [directions]"""
import sys
sys.path.insert(0, 'tools/research90')
import numpy as np, dump90 as d

LUM = np.array([0.2126, 0.7152, 0.0722])


def steps():
    out = []
    for k in range(32):
        octant, major = k // 4, k % 4
        v = np.ones(3, int)
        if major < 3:
            v[major] = 3
        out.append(v * (1 - 2 * np.array([octant & 1, (octant >> 1) & 1, octant >> 2])))
    return out


STEPS = steps()


def taps(step):
    m = np.abs(step); axis = int(np.argmax(m)) if not (m[0] >= max(m[1], m[2])) else 0
    axis = 0 if m[0] >= max(m[1], m[2]) else 1 if m[1] >= m[2] else 2
    u, v = (axis + 1) % 3, (axis + 2) % 3
    shift = np.array([m[u], m[v]]) / m[axis]
    out = []
    for i in range(4):
        corner = np.array([i % 2, i // 2])
        w = np.where(corner == 1, shift, 1 - shift).prod()
        off = np.zeros(3, int)
        off[axis] = -np.sign(step[axis]); off[u] = -corner[0] * np.sign(step[u]); off[v] = -corner[1] * np.sign(step[v])
        out.append((w, off))
    return out


def halves(words, high):
    x = (words >> 16) if high else (words & 0xffff)
    return x.astype(np.uint16).view(np.float16).astype(np.float64)


def load(prefix, level):
    D = d.load(prefix)
    side = d.SIDES[level]; n = side ** 3
    f = D['field'][d.DIRECTIONS * d.FIRST[level]: d.DIRECTIONS * (d.FIRST[level] + n)].reshape(d.DIRECTIONS, n, 4)
    inc = np.stack([halves(f[..., c], False) for c in range(4)], -1)
    out = np.stack([halves(f[..., c], True) for c in range(4)], -1)
    cells, centers = d.world_cells(D, level)
    grid = D['grids'][level]; w = grid[3]
    local = np.stack(np.unravel_index(np.arange(n), (side, side, side), order='F'), 1)  # x fastest
    share = np.clip(0.5 * side - np.abs(((local + 0.5) * w + grid[:3]) / w).max(1), 0, 1)
    I = inc[..., :3] @ LUM; O = out[..., :3] @ LUM
    tapsum = np.full((32, n), np.nan)
    for k in range(32):
        acc = np.zeros(n); ok = np.ones(n, bool)
        for wgt, off in taps(STEPS[k]):
            if wgt == 0:
                continue
            q = local + off
            inside = np.all((q >= 0) & (q < side), 1)
            idx = np.where(inside, q[:, 0] + side * (q[:, 1] + side * q[:, 2]), 0)
            acc += wgt * O[k, idx]; ok &= inside
        tapsum[k] = np.where(ok, acc, np.nan)
    with np.errstate(divide='ignore', invalid='ignore'):
        passing = np.where(inc[..., 3] > 0, out[..., 3] / inc[..., 3], np.nan)
    own = np.where(share[None, :] >= 1, O - I * passing, np.nan)
    return dict(cells=cells, centers=centers, I=I, O=O, taps=tapsum, dropped=tapsum - I, own=own, share=share,
                key={tuple(c): i for i, c in enumerate(cells)}, side=side)


def main():
    a, b, level, mode = sys.argv[1], sys.argv[2], int(sys.argv[3]), sys.argv[4]
    A, B = load(a, level), load(b, level)
    pairs = [(i, B['key'][tuple(c)]) for i, c in enumerate(A['cells']) if tuple(c) in B['key']]
    ia = np.array([p[0] for p in pairs]); ib = np.array([p[1] for p in pairs])
    if mode == 'rank':
        for q in ('own', 'dropped', 'O'):
            dq = B[q][:, ib] - A[q][:, ia]
            flat = np.argsort(-np.nan_to_num(np.abs(dq)), axis=None)[:12]
            print(f'largest changes of {q} (level {level}):')
            for f in flat:
                k, j = np.unravel_index(f, dq.shape)
                print(f'  cell {tuple(np.round(A["centers"][ia[j]], 2))} dir {k} {tuple(STEPS[k])}: {A[q][k, ia[j]]:.4g} -> {B[q][k, ib[j]]:.4g}'
                      f' (in {A["I"][k, ia[j]]:.4g} -> {B["I"][k, ib[j]]:.4g}, out {A["O"][k, ia[j]]:.4g} -> {B["O"][k, ib[j]]:.4g})')
        return
    box = np.array([float(v) for v in sys.argv[5:11]])
    cen = A['centers'][ia]
    inbox = np.all((cen >= box[0::2]) & (cen <= box[1::2]), 1)
    dI = (B['I'][:, ib] - A['I'][:, ia])[:, inbox].sum(1)
    tot = A['I'][:, ia][:, inbox].sum(1)
    dirs = [int(x) for x in sys.argv[11].split(',')] if len(sys.argv) > 11 else list(np.argsort(dI)[:4])
    print(f'level {level}, box cells {inbox.sum()}; incoming change per direction (sum over the box), the largest falls:')
    for k in np.argsort(dI)[:6]:
        print(f'  dir {k} {tuple(STEPS[k])}: {tot[k]:.4g} -> {tot[k] + dI[k]:.4g} ({100 * dI[k] / max(tot[k], 1e-9):+.1f}%)')
    for k in dirs:
        # start at the box cell with the largest fall in this direction
        js = np.where(inbox)[0]
        j = js[np.argmin(B['I'][k, ib[js]] - A['I'][k, ia[js]])]
        cell = A['cells'][ia[j]]
        print(f'trace dir {k} {tuple(STEPS[k])} from cell {tuple(np.round(A["centers"][ia[j]], 2))}:')
        for hop in range(20):
            jA = A['key'].get(tuple(cell)); jB = B['key'].get(tuple(cell))
            if jA is None or jB is None:
                print('   leaves a grid'); break
            row = ' '.join(f'{q} {A[q][k, jA]:.4g}->{B[q][k, jB]:.4g}' for q in ('I', 'O', 'own', 'dropped'))
            print(f'   {tuple(np.round(A["centers"][jA], 2))} share {A["share"][jA]:.2f}->{B["share"][jB]:.2f}: {row}')
            # heaviest tap
            wgt, off = max(taps(STEPS[k]), key=lambda t: t[0])
            cell = cell + off


if __name__ == '__main__':
    main()
