# probe.py <S> <frame> <x> <y>: at render pixel (x, y), the mirror ray of the ground and rays around it at 5 degree steps: what each
# meets first (pt hit) and the radiance that the first surface sends of its direct light (pt rad).
import sys, os, subprocess, numpy as np
exec(open(sys.argv[1] + '/split_lib.py').read()); exec(open(sys.argv[1] + '/rays_lib.py').read())
f, x, y = int(sys.argv[2]), int(sys.argv[3]), int(sys.argv[4])
shade, g = shaded(f); r = rays(f)[y, x]; t = g['dist'][y, x]; n = g['n'][y, x]; p = r * t + n * 1e-3
m = r - 2 * (r @ n) * n
print('pixel', x, y, 'shadowed', shade[y, x], 'distance %.2f' % t, 'normal', np.round(n, 3), 'view elevation %.1f deg' % np.degrees(np.arcsin(m @ n)))
up = n; side = np.cross(m, up); side /= np.linalg.norm(side); fwd = np.cross(up, side)
el0 = np.arcsin(m @ n); dirs = []
for de in [0, 5, 10, 20]:
    for da in [-20, 0, 20]:
        e, a = el0 + np.radians(de), np.radians(da); dirs.append(np.cos(e) * (np.cos(a) * fwd + np.sin(a) * side) + np.sin(e) * up)
pts = np.concatenate([np.tile(p, (len(dirs), 1)), np.array(dirs)], -1)
pts.astype(np.float64).tofile(f'{S}/pt8/inp.bin')
for mode, k in [('hit', 7), ('rad', 5)]:
    subprocess.run([f'{S}/pt8/pt', f'{S}/dump/full', f'{f:03d}', mode, f'{S}/pt8/inp.bin', f'{S}/pt8/outp.bin', '64'], check=True, stderr=subprocess.DEVNULL)
    o = np.fromfile(f'{S}/pt8/outp.bin').reshape(-1, k)
    if mode == 'hit': hits = o
    else: rad = o
for i, d in enumerate(dirs):
    h = hits[i]; dist = np.linalg.norm(h[1:4] - p) if h[0] else np.inf
    print(f'  ray +{[0,5,10,20][i//3]:2d} deg up, {[-20,0,20][i%3]:+3d} deg side: hit {int(h[0])} at {dist:7.2f} m normal {np.round(h[4:7], 2)} radiance {rad[i, 0]:.3f}')
