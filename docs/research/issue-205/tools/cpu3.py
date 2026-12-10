# cpu3.py: the study's CPU model at w30, k = 3, for directions 14 and 10 at the walk's 4 cells: per part, the exact border
# light (the tracer's light of the part's directions from the place on the box's face, as turn.py's borders()) at the place
# where the cell's sweep line leaves the box, and the CPU sweep's carried light (turn.py's sweepW with the dump's weights).
import sys, os, numpy as np; sys.path.insert(0, os.getcwd())
sys.argv = ['turn.py', 'w30', '3']
src = open('turn.py').read().split('ROWS=dict(')[0]
exec(src)
CELLS = [2078, 1754, 1430, 1106]; k = 3
PA, P = parts(k); B = borders(PA, P); NP = [len(P[d]) for d in range(32)]
print('parts per cone', min(NP), max(NP))
out = {}
for p in range(9):
    pick = lambda L, d, C, p=p: np.full(len(C), p % NP[d])
    bord = lambda d, o, p=p: B[d, p % NP[d]][ID(o)]
    F = sweepW(bord, Wturn(P, pick))[2]
    for d in (14, 10):
        out[d, p] = F[d][CELLS]
# whole cones: exact border of the cone's mean
Bw = {}
for d in range(32):
    s = D == d; b = np.zeros(8000); b[I[s]] = X[s].mean(1); Bw[d] = b
Fw = sweepW(lambda d, o: Bw[d][ID(o)], Wdump)[2]
for d in (14, 10):
    print(f'd{d}: whole cone, CPU sweep at the 4 cells', np.round(Fw[d][CELLS], 3))
    for p in range(9):
        print(f'  part {p}: share {P[d][p]["share"]:.3f} up {P[d][p]["up"]:.4f}  CPU sweep {np.round(out[d, p], 3)}  sum {out[d, p].sum():.3f}')
np.savez(os.environ['S'] + '/p205d/cpu3.npz', **{f'd{d}p{p}': out[d, p] for (d, p) in out}, **{f'w{d}': Fw[d][CELLS] for d in (14, 10)})
