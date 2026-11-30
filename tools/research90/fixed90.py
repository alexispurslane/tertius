"""RESEARCH tool code of #90, never for merge: for each walk picture frame k (cockpit-k), the scene light (HDR, Rec. 709 luminance) at fixed
points of the right wall in the base walk's and the volume-off walk's dumps, at frames k-1 and k. The points are the
pixels of a box (full-size pixels) at frame k-1 of the base dump, placed in the frame by the G-buffer's distance and the
fitted camera, and found again at frame k by projection (kept where the distance agrees within 3 cm). Beside them: the
volume's transmission d.a and its own diffuse light d.rgb at those points (recon90), and the per-frame change of each.
usage: fixed90.py <dumps> <dumps-off> <first k> <last k> [box x0,y0,x1,y1]"""
import sys
sys.path.insert(0, 'tools/research90')
import numpy as np, dump90 as d, gbuf90 as g
sys.argv[0] = 'tools/research90/recon90.py'
exec(open('tools/research90/recon90.py').read().split('def filtered_all')[0])
from recon90 import read
on, off, first, last = sys.argv[1], sys.argv[2], int(sys.argv[3]), int(sys.argv[4])
box = [int(v) for v in (sys.argv[5] if len(sys.argv) > 5 else '1040,400,1180,520').split(',')]
lum = np.array([0.2126, 0.7152, 0.0722])
s = 848 / 1280
cams = {}
def cam(shown):
    if shown not in cams:
        dist, nr, _ = g.load(f'{on}/volume-{shown}')
        _, y, p = g.fitfine(dist, g.octa(nr[..., 2:4]), 0.0, np.radians(-12.4), span=1.5, step=0.1)
        cams[shown] = (y, p)
    return cams[shown]
print('| frame | base HDR change | off HDR change | off - base change | transmission d.a | volume light d.rgb change |')
print('|---|---|---|---|---|---|')
for k in range(first, last + 1):
    a, b = k - 1 + 1, k + 1          # shown = picture frame + 1 (the dump's HDR matches cockpit-<shown - 1>)
    dist, nr, hdr = g.load(f'{on}/volume-{a}')
    y, p = cam(a)
    ys, xs = np.mgrid[int(box[1] * s):int(box[3] * s), int(box[0] * s):int(box[2] * s)]
    ys, xs = ys.ravel(), xs.ravel()
    A = d.load(f'{on}/volume-{a}')['anchor']
    fp = g.world(dist, y, p)[ys, xs] - A
    ng = g.octa(nr[..., 2:4])[ys, xs]; ns = g.octa(nr[..., 0:2])[ys, xs]
    vals = {}
    for tag, src in (('on', on), ('off', off)):
        for shown in (a, b):
            dd, _, hh = g.load(f'{src}/volume-{shown}')
            yy, pp = cam(shown)
            An = np.array([float(v) for v in open(f'{src}/volume-{shown}-meta.txt').read().split('\n')[1].split()[3:6]])
            X, Y, R = g.project(fp + An, yy, pp)
            xi = np.clip(np.round(X).astype(int), 0, g.W - 1); yi = np.clip(np.round(Y).astype(int), 0, g.H - 1)
            vals[(tag, shown)] = (hh[yi, xi, :3] @ lum, np.abs(dd[yi, xi] - R) < 0.03)
    keep = vals[('on', a)][1] & vals[('on', b)][1] & vals[('off', a)][1] & vals[('off', b)][1]
    m = lambda t, sh: vals[(t, sh)][0][keep].mean()
    on0, on1, of0, of1 = m('on', a), m('on', b), m('off', a), m('off', b)
    _, ta = read(f'{on}/volume-{a}', fp[keep], ng[keep], ns[keep])
    _, tb = read(f'{on}/volume-{b}', fp[keep], ng[keep], ns[keep])
    va, vb = (ta[:, :3] @ lum).mean(), (tb[:, :3] @ lum).mean()
    print(f'| {k} | {100 * (on1 / on0 - 1):+.1f}% | {100 * (of1 / of0 - 1):+.1f}% | {100 * ((of1 - on1) / (of0 - on0) - 1):+.1f}% '
          f'| {ta[:, 3].mean():.3f} -> {tb[:, 3].mean():.3f} | {100 * (vb / va - 1):+.1f}% |', flush=True)
