# sheet.py <S> <samples> <frames...>: per frame a row of four images at cells of 8 x 8 render pixels, over the shadowed ground only:
# the film frame, the renderer's reflection with the kept map, with the settled map, and the trace's reflection (4 pixels per cell).
# Reflection in scene units, shown as min(value / 3, 1) in gray; cells that are not shadowed ground show the frame dimmed to a quarter.
import sys, os, subprocess, numpy as np
exec(open(sys.argv[1] + '/split_lib.py').read()); exec(open(sys.argv[1] + '/rays_lib.py').read())
from PIL import Image
NS = int(sys.argv[2]); C = 8; h, w = H // C, W // C; rows = []
def refl(root, f):
    r = lambda v: np.fromfile(f'{S}/{root}/{v}/hdr-{f:03d}.bin', np.float32).reshape(H, W, 4)[..., :3] @ LUM
    return r('full') - r('view1') - r('view2')
for f in map(int, sys.argv[3:]):
    shade, g = shaded(f); ray = rays(f); rng = np.random.default_rng(f)
    frame = np.asarray(Image.open(f'{S}/full/board-{f:06d}.png').convert('L').resize((W, H))).astype(float) / 255
    imgs = [np.zeros((h, w)) for _ in range(3)]; mask = np.zeros((h, w), bool); pts = []; cells = []
    rk, re = refl('dump', f), refl('dumpe', f)
    for cy in range(h):
        for cx in range(w):
            m = shade[cy * C:(cy + 1) * C, cx * C:(cx + 1) * C]
            if m.sum() < 32: continue
            ys, xs = np.nonzero(m); ys, xs = ys + cy * C, xs + cx * C
            imgs[0][cy, cx] = rk[ys, xs].mean(); imgs[1][cy, cx] = re[ys, xs].mean(); mask[cy, cx] = True
            k = rng.choice(len(ys), 4, replace=False); t = g['dist'][ys[k], xs[k]]; r = ray[ys[k], xs[k]]
            pts.append(np.concatenate([r * np.maximum(t - .05, 0)[:, None], r], -1)); cells.append((cy, cx))
    np.concatenate(pts).astype(np.float64).tofile(f'{S}/pt8/ins-{f}.bin')
    subprocess.run([f'{S}/pt8/pt', f'{S}/dump/full', f'{f:03d}', 'spec', f'{S}/pt8/ins-{f}.bin', f'{S}/pt8/outs-{f}.bin', str(NS)], check=True, env={**os.environ, 'ALPHA': '0.1444', 'F0': '0.04'}, stderr=subprocess.DEVNULL)
    tr = (np.fromfile(f'{S}/pt8/outs-{f}.bin').reshape(-1, 6)[:, :3] @ LUM).reshape(-1, 4).mean(1)
    for (cy, cx), v in zip(cells, tr): imgs[2][cy, cx] = v
    far = np.zeros((h, w), bool)
    for cy, cx in cells: far[cy, cx] = np.median(g["dist"][cy * C:(cy + 1) * C, cx * C:(cx + 1) * C][shade[cy * C:(cy + 1) * C, cx * C:(cx + 1) * C]]) > 12
    for name, sel in [("ground beyond 12 m (under the hull)", far & mask), ("ground within 12 m (in the terminal)", ~far & mask)]:
        print(f"{f:3d} {name}: cells {sel.sum():4d} kept {imgs[0][sel].mean():.3f} settled {imgs[1][sel].mean():.3f} trace {imgs[2][sel].mean():.3f}")
    back = frame.reshape(h, C, w, C).mean((1, 3)) * 0.25
    row = [frame] + [np.kron(np.where(mask, np.minimum(i / 3, 1), back), np.ones((C, C))) for i in imgs]
    rows.append(np.concatenate(row, 1))
Image.fromarray((np.concatenate(rows, 0) * 255).astype(np.uint8)).resize((4 * W // 2, len(rows) * H // 2)).save(f'{S}/reflection-sheet.png')
