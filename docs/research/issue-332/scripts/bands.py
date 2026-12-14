# bands.py <dump.bin> <scene>: the floor's light over the trace in each band of the foot, the floor point from the view
# ray's meeting with the floor plane (no jitter in the test's frames).
import sys, numpy as np
W, H = 640, 360
hdr = np.fromfile(sys.argv[1], np.float32).reshape(H, W, 4)[..., :3]
scene = sys.argv[2]
def rot(axis, a):
    c, s = np.cos(a), np.sin(a); x, y, z = axis
    return np.array([[c+x*x*(1-c), x*y*(1-c)-z*s, x*z*(1-c)+y*s], [y*x*(1-c)+z*s, c+y*y*(1-c), y*z*(1-c)-x*s], [z*x*(1-c)-y*s, z*y*(1-c)+x*s, c+z*z*(1-c)]])
R = rot((1, 0, 0), -np.radians(50)) if scene == 'box' else rot((0, 1, 0), -np.radians(20)) @ rot((1, 0, 0), -np.radians(12))
right, up, fwd = R @ [1, 0, 0], R @ [0, 1, 0], R @ [0, 0, -1]
ty = np.tan(np.pi / 6); tx = ty * W / H
X, Y = np.meshgrid(np.arange(W) + .5, np.arange(H) + .5)
nx, ny = X / W * 2 - 1, Y / H * 2 - 1
ray = fwd + nx[..., None] * tx * right - ny[..., None] * ty * up
t = -1.5 / ray[..., 1]
p = ray * t[..., None]
ok = t > 0
if scene == 'box':
    gap = p[..., 2] + 1.25; ok &= np.abs(p[..., 0]) < 0.2
    trace = np.array([[1.3154]*3, [1.5341]*3, [1.6013]*3, [1.7205]*3, [1.8745]*3])
else:
    gap = 1.5 - p[..., 0]; ok &= (p[..., 2] < -2) & (p[..., 2] > -6)
    trace = np.array([[1.9043, 1.3323, 1.2958], [1.9140, 1.3428, 1.3059], [1.9123, 1.3380, 1.3007], [1.9289, 1.3545, 1.3169], [1.9376, 1.3684, 1.3307]])
L = np.array([.2126, .7152, .0722])
ends = [0, .01, .02, .04, .06, .10]
E = T = 0
for i in range(5):
    m = ok & (gap >= ends[i]) & (gap < ends[i+1])
    e = hdr[m].mean(0); n = m.sum()
    print(f'{ends[i]:.2f}-{ends[i+1]:.2f} n={n:4d} ratio rgb', np.round(e / trace[i], 3))
    E += hdr[m].sum(0) @ L; T += n * trace[i] @ L
print('foot', round(E / T, 3))
