"""RESEARCH tool code of #90, never for merge: at one picture frame, at the pixels of a box, the scene light (HDR, Rec. 709
luminance) of four walks that differ only in the environment map's lag and the light volume: settled map (every face
redrawn) or lagging map, volume on or off. The direct light and the volume do not read the map, so lagging minus
settled holds only the map's diffuse and specular terms. With the volume on, the composite scales the map's diffuse term
by d.a and its specular term by g.a (volume_receive.glsl applyLightVolume); this tool reads both at the box's pixels from
the dump, with the volume's own diffuse light d.rgb and glossy light g.rgb (luminance of the read, before the material's
factors).
usage: terms90.py <frame> <box x0,y0,x1,y1 (full-size pixels)> <settled on> <settled off> <lag on> <lag off> [png dirs a,b]"""
import sys
sys.path.insert(0, 'tools/research90')
import numpy as np, dump90 as d, gbuf90 as g, cv2
from recon90 import filtered_all, lobes
frame = int(sys.argv[1]); box = [int(v) for v in sys.argv[2].split(',')]
dirs = sys.argv[3:7]
shown = frame + 1
lum = np.array([0.2126, 0.7152, 0.0722])
s = 848 / 1280
ys, xs = np.mgrid[int(box[1] * s):int(box[3] * s), int(box[0] * s):int(box[2] * s)]
ys, xs = ys.ravel(), xs.ravel()
tot = {}
for name, dd in zip(('settled on', 'settled off', 'lag on', 'lag off'), dirs):
    dist, nr, hdr = g.load(f'{dd}/volume-{shown}')
    tot[name] = hdr[ys, xs, :3] @ lum
    if name == 'settled on':
        dist0, n0 = dist, nr
    else:
        assert np.abs(dist[ys, xs] - dist0[ys, xs]).max() < 1e-4, name + ' sees other geometry'
ok = dist0[ys, xs] > 0
D = d.load(f'{dirs[0]}/volume-{shown}'); F = filtered_all(f'{dirs[0]}/volume-{shown}')
c, yaw, pitch = g.fitfine(dist0, g.octa(n0[..., 2:4]), 0.0, np.radians(-12.4), span=1.5, step=0.1)
pos = g.world(dist0, yaw, pitch)[ys, xs][ok]
ng = g.octa(n0[..., 2:4])[ys, xs][ok]; ns = g.octa(n0[..., 0:2])[ys, xs][ok]
inc = pos / np.linalg.norm(pos, axis=1, keepdims=True)
refl = inc - 2 * (inc * ns).sum(1, keepdims=True) * ns
dsum = np.zeros((len(pos), 4)); dsum[:, 3] = 1; gsum = dsum.copy(); remaining = np.ones(len(pos))
for L in range(3):
    grid = D['grids'][L]; w = grid[3]; side = d.SIDES[L]
    p = (pos - grid[:3]) / w
    weight = remaining * np.clip(0.5 * side - 1.5 - np.abs(pos / w).max(1), 0, 1)
    local = np.clip(p + 0.45 * ng - 0.5, 0, side - 1); base = np.floor(local).astype(int); f = local - base
    ld = np.zeros((len(pos), 4)); lg = np.zeros((len(pos), 4))
    for i in range(8):
        cc = np.array([i % 2, (i // 2) % 2, i // 4]); ww = np.where(cc == 1, f, 1 - f).prod(1)
        q = np.minimum(base + cc, side - 1); idx = d.FIRST[L] + q[:, 0] + side * (q[:, 1] + side * q[:, 2])
        ld += ww[:, None] * lobes(F, idx, ns)
        lg += ww[:, None] * lobes(F[:, 6:], idx, refl)
    dsum += weight[:, None] * (ld - [0, 0, 0, 1]); gsum += weight[:, None] * (lg - [0, 0, 0, 1]); remaining -= weight
da, ga = np.clip(dsum[:, 3], 0, 1), np.clip(gsum[:, 3], 0, 1)
m = lambda k: tot[k][ok].mean()
print(f'frame {frame}, box {box}: {ok.sum()} pixels, mean distance {np.linalg.norm(pos, axis=1).mean():.2f} m, '
      f'normal {np.round(ng.mean(0), 2)}')
print('| quantity | value |\n|---|---|')
for k in tot:
    print(f'| scene light, {k} | {m(k):.5f} |')
don, doff = m('lag on') - m('settled on'), m('lag off') - m('settled off')
print(f'| lag minus settled, volume on | {don:+.5f} ({100 * don / m("settled on"):+.1f}% of the settled pixel) |')
print(f'| lag minus settled, volume off | {doff:+.5f} ({100 * doff / m("settled off"):+.1f}%) |')
print(f'| ratio on / off | {don / doff:.3f} |')
print(f'| d.a, transmission of the map\'s diffuse term | {da.mean():.3f} (10th to 90th percentile {np.percentile(da, 10):.3f} to {np.percentile(da, 90):.3f}) |')
print(f'| g.a, transmission of the map\'s specular term | {ga.mean():.3f} ({np.percentile(ga, 10):.3f} to {np.percentile(ga, 90):.3f}) |')
print(f'| d.rgb, the volume\'s own diffuse read (luminance) | {(dsum[:, :3] @ lum).mean():.5f} |')
print(f'| g.rgb, the volume\'s own glossy read (luminance) | {(gsum[:, :3] @ lum).mean():.5f} |')
if len(sys.argv) > 7:
    a, b = sys.argv[7].split(',')
    L8 = lambda dd: (cv2.imread(f'{dd}/cockpit-{frame:06d}.png')[:, :, ::-1].astype(np.float32) @ lum.astype(np.float32))[box[1]:box[3], box[0]:box[2]].mean()
    print(f'| picture, settled / lag (levels of 255) | {L8(a):.1f} / {L8(b):.1f} |')
