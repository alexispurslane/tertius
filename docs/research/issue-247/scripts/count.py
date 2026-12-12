# count.py <dump dir> <frames...>: the screen tracer's reflection rays of a frame, from its records: block rays (one per 2 x 2
# block) and own rays (pixels whose plan holds PlanOwnReflection), how many traced, and how many of those left the screen
# (hit distance 0).
import sys, os, numpy as np
D = sys.argv[1]
for f in map(int, sys.argv[2:]):
    def rd(n):
        a = np.fromfile(f'{D}/{n}-{f:03d}.bin', np.float32); return a
    plan = rd('plan'); n = plan.size
    W = 1280 if n == 1280 * 720 else None
    H = n // W
    plan = plan.reshape(H, W)
    bl = rd('blocklight').reshape(-1, 4); br = rd('blockray').reshape(-1, 4)
    ol = rd('ownlight').reshape(H, W, 4); orr = rd('ownray').reshape(H, W, 4)
    bt = (br[:, 3].astype(np.uint32) & 1) == 1; bm = bt & (bl[:, 3] == 0)
    own = (plan.astype(np.uint32) & 1) == 1; ot = own & ((orr[..., 3].astype(np.uint32) & 1) == 1); om = ot & (ol[..., 3] == 0)
    print(f'{os.path.basename(D)} frame {f}: block rays traced {bt.sum():7d}, left the screen {bm.sum():7d} ({bm.sum() / max(bt.sum(), 1):.0%}) | own rays traced {ot.sum():7d}, left {om.sum():7d} ({om.sum() / max(ot.sum(), 1):.0%}) | all misses {bm.sum() + om.sum():7d} of {bt.sum() + ot.sum():7d}')
