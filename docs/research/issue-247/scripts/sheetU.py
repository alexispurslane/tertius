# sheetU.py <S> <frames...>: the ground's reflection of main (dump) and of the fix (dumpU) on the cells of sheet.py, against the trace that
# sheet.py stored (pt8/outs-<f>.bin, the same cells and pixels: the same seed per frame). Prints per frame and region the means, and the
# 10th to 90th percentile of the trace's cells; writes reflection-sheet-u.png: rows are frames; columns the fix's frame, main's reflection,
# the fix's reflection and the trace's, as min(value / 3, 1) on the shadowed ground.
import sys, numpy as np
exec(open(sys.argv[1] + '/split_lib.py').read()); exec(open(sys.argv[1] + '/rays_lib.py').read())
from PIL import Image
C = 8; h, w = H // C, W // C; rows = []
def refl(root, f):
    r = lambda v: np.fromfile(f'{S}/{root}/{v}/hdr-{f:03d}.bin', np.float32).reshape(H, W, 4)[..., :3] @ LUM
    return r('full') - r('view1') - r('view2')
for f in map(int, sys.argv[2:]):
    shade, g = shaded(f); rng = np.random.default_rng(f)
    frame = np.asarray(Image.open(f'{S}/v/ufull/board-{f:06d}.png').convert('L').resize((W, H))).astype(float) / 255
    imgs = [np.zeros((h, w)) for _ in range(3)]; mask = np.zeros((h, w), bool); cells = []
    rm, ru = refl('dump', f), refl('dumpU', f)
    for cy in range(h):
        for cx in range(w):
            m = shade[cy * C:(cy + 1) * C, cx * C:(cx + 1) * C]
            if m.sum() < 32: continue
            ys, xs = np.nonzero(m); ys, xs = ys + cy * C, xs + cx * C
            imgs[0][cy, cx] = rm[ys, xs].mean(); imgs[1][cy, cx] = ru[ys, xs].mean(); mask[cy, cx] = True
            rng.choice(len(ys), 4, replace=False); cells.append((cy, cx))
    tr = (np.fromfile(f'{S}/pt8/outs-{f}.bin').reshape(-1, 6)[:, :3] @ LUM).reshape(-1, 4).mean(1)
    assert len(tr) == len(cells), (len(tr), len(cells))
    for (cy, cx), v in zip(cells, tr): imgs[2][cy, cx] = v
    far = np.zeros((h, w), bool)
    for cy, cx in cells: far[cy, cx] = np.median(g["dist"][cy * C:(cy + 1) * C, cx * C:(cx + 1) * C][shade[cy * C:(cy + 1) * C, cx * C:(cx + 1) * C]]) > 12
    for name, sel in [("under the hull, beyond 12 m", far & mask), ("terminal, within 12 m", ~far & mask)]:
        t = imgs[2][sel]
        print(f"{f:3d} {name:28s} cells {sel.sum():4d} main {imgs[0][sel].mean():.3f} fix {imgs[1][sel].mean():.3f} trace {t.mean():.3f} (cells p10 {np.percentile(t, 10):.3f} p90 {np.percentile(t, 90):.3f})")
    back = frame.reshape(h, C, w, C).mean((1, 3)) * 0.25
    rows.append(np.concatenate([frame] + [np.kron(np.where(mask, np.minimum(i / 3, 1), back), np.ones((C, C))) for i in imgs], 1))
Image.fromarray((np.concatenate(rows, 0) * 255).astype(np.uint8)).resize((4 * W // 2, len(rows) * H // 2)).save(f'{S}/reflection-sheet-u.png')
