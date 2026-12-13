# kept_share_bins.py <kept.mkv> <a.mkv> <b.mkv> <first> <outdir>: per-pixel grain and flicker of films a and b (as
# issue-292/grainmap.py), the mean luma of the kept-share film, and the extra grain b - a binned by that luma, over the
# floor rows 0.6 to 1 and over the whole frame. Saves the mean kept-share map and the grain difference as PNGs.
import sys, subprocess, json
import numpy as np
from PIL import Image
def size(p):
    s = json.loads(subprocess.run(['ffprobe', '-v', 'error', '-select_streams', 'v:0', '-show_entries', 'stream=width,height',
                                   '-of', 'json', p], capture_output=True, text=True).stdout)['streams'][0]
    return s['width'], s['height']
def film(p):
    W, H = size(p)
    raw = subprocess.run(['ffmpeg', '-v', 'error', '-i', p, '-vf', 'format=gray', '-f', 'rawvideo', '-'], capture_output=True).stdout
    return np.frombuffer(raw, np.uint8).reshape(-1, H, W)
def box5(a):
    p = np.pad(a, 2, mode='edge'); c = np.pad(np.cumsum(np.cumsum(p, 0), 1), ((1, 0), (1, 0)))
    return (c[5:, 5:] - c[:-5, 5:] - c[5:, :-5] + c[:-5, :-5]) / 25
known_p, a_p, b_p, first, out = sys.argv[1], sys.argv[2], sys.argv[3], int(sys.argv[4]), sys.argv[5]
def maps(p):
    v = film(p)[first:]
    g = np.zeros(v.shape[1:]); fl = np.zeros(v.shape[1:])
    for i in range(len(v)):
        f = v[i].astype(np.float32); g += np.abs(f - box5(f))
        if i >= 2: fl += np.abs(v[i].astype(np.float32) - 2 * v[i - 1] + v[i - 2])
    return g / len(v), fl / (len(v) - 2), v
ga, fa, va = maps(a_p); gb, fb, vb = maps(b_p)
kv = film(known_p)[first:].astype(np.float32); k = kv.mean(0)
H, W = k.shape
Image.fromarray(k.clip(0, 255).astype(np.uint8)).save(f'{out}/known-mean.png')
Image.fromarray(kv[120 - first].clip(0, 255).astype(np.uint8)).save(f'{out}/known-120.png')
d = gb - ga
rgb = np.zeros((H, W, 3), np.uint8)
rgb[..., 0] = (np.clip(d, 0, 4) / 4 * 255).astype(np.uint8); rgb[..., 2] = (np.clip(-d, 0, 4) / 4 * 255).astype(np.uint8)
Image.fromarray(rgb).save(f'{out}/grain-diff.png')
for name, rows in (('floor rows 0.6 to 1', slice(int(0.6 * H), H)), ('whole frame', slice(0, H))):
    kk = k[rows].ravel(); dd = d[rows].ravel(); df = (fb - fa)[rows].ravel()
    print(name, 'grain a', round(float(ga[rows].mean()), 4), 'b', round(float(gb[rows].mean()), 4))
    qs = np.quantile(kk, np.linspace(0, 1, 11))
    for i in range(10):
        m = (kk >= qs[i]) & (kk <= qs[i + 1])
        print(f'  known luma {qs[i]:6.1f} to {qs[i + 1]:6.1f}: pixels {m.sum():7d}, extra grain {dd[m].mean():+.4f}, '
              f'extra flicker {df[m].mean():+.4f}')
    print('  correlation of known luma with extra grain', round(float(np.corrcoef(kk, dd)[0, 1]), 3),
          'with extra flicker', round(float(np.corrcoef(kk, df)[0, 1]), 3))
