# capture_steps.py <readout tool folder> <readouts: eased> <at once> <every face>: what a freshly drawn face of the environment map does
# to the indirect light of the walk (#45). A readout frame holds the indirect diffuse and the indirect specular light, each
# 0.5 + (log2(luminance) + 4) / 16, and the roughness, at --exposure 0 with bloom off. "Every face" draws every face of every map in
# each frame, so no face is ever older than the frame: the control without a capture step.
# A step = the change of a tile's mean light from one frame to the next, less the mean change of the frames beside it, as a share (%) of
# the tile's indirect light, or of the film's median tile where the tile is darker. A frame has 64 x 36 tiles. A class of roughness counts a tile where it covers 60% of it in all four frames.
import sys, glob, numpy as np
from PIL import Image
sys.path.insert(0, sys.argv[1])
from readout import decode
from concurrent.futures import ProcessPoolExecutor
H, W = 36, 64
lin = lambda x: 2 ** ((np.clip(x, .02, .98) - .5) * 16 - 4)  # the sky and the lamps' faces leave the range
CLASSES = (('below 0.4', 0, .395), ('0.4 to 0.5', .395, .5), ('0.5 and more', .5, 2))
def tiles(path):
    v = decode(path); h, w = v.shape[0] // H * H, v.shape[1] // W * W; v = v[:h, :w]
    box = lambda a: a.reshape(H, h // H, W, w // W).mean((1, 3))
    d, s, r = lin(v[..., 0]), lin(v[..., 1]), v[..., 2]
    return np.stack([box(d), box(s)] + [box(((r >= lo) & (r < hi)) * 1.) for _, lo, hi in CLASSES])
def film(folder):
    with ProcessPoolExecutor() as pool: return np.array(list(pool.map(tiles, sorted(glob.glob(folder + '/cockpit-*.png')))))
def steps(t, term):
    c = np.diff(t[:, term], axis=0); total = t[:, 0] + t[:, 1]
    return 100 * (c[1:-1] - (c[:-2] + c[2:]) / 2) / np.maximum((total[1:-2] + total[2:-1]) / 2, np.median(total))
if __name__ == '__main__':
    F = {n: film(p) for n, p in zip(('eased', 'at once', 'every face'), sys.argv[2:5])}
    print({n: f.shape for n, f in F.items()})
    for k, (name, _, _) in enumerate(CLASSES):
        m = F['eased'][:, 2 + k] > .6; ok = m[:-3] & m[1:-2] & m[2:-1] & m[3:]
        if not ok.any(): print(name, 'no tiles'); continue
        print(f'roughness {name}: {ok.sum()} steps of tiles')
        for n, f in F.items():
            for term, label in ((1, 'specular'), (0, 'diffuse')):
                s = np.abs(steps(f, term))[ok]
                print(f'  {n:10s} {label:8s} 99th {np.percentile(s, 99):6.2f}%  99.9th {np.percentile(s, 99.9):6.2f}%  largest {s.max():6.2f}%  over 5%: {(s > 5).sum()}')
        for n in ('at once', 'eased'):
            e = np.where(ok, np.abs(steps(F[n], 1)) - np.abs(steps(F['every face'], 1)), -1)
            print(f'  {n}: specular steps more than 5% beyond every face: {(e > 5).sum()}, more than 20%: {(e > 20).sum()}')
            for i in np.argsort(e.ravel())[::-1][:4]:
                f, y, x = np.unravel_index(i, e.shape)
                print(f'    x{x} y{y}, readouts {f + 1} to {f + 2}:', ' | '.join(f'{m} {" ".join(f"{v:.3f}" for v in t[max(f - 1, 0):f + 5, 1, y, x])} (step {steps(t, 1)[f, y, x]:+.1f}%, diffuse {steps(t, 0)[f, y, x]:+.1f}%)' for m, t in F.items()))
    # The two patches whose reflection jumps when a face is drawn, over the frames in which the patch stays on its surface.
    for label, y, x, lo, hi in (("person's back", 17, slice(31, 33), 78, 110), ('lamp housing', slice(4, 7), slice(7, 10), 76, 90)):
        print(f'patch {label}, frames {lo} to {hi}')
        for n, t in F.items():
            p = t[:, :2, y, x].reshape(len(t), 2, -1).mean(2)[:, :, None, None]; s = {k: steps(p, k)[:, 0, 0] for k in (0, 1)}
            print(f'  {n:10s} largest step: specular {np.abs(s[1][lo - 1:hi - 1]).max():5.1f}%  diffuse {np.abs(s[0][lo - 1:hi - 1]).max():5.1f}% | specular light', *(f'{v:.4f}' for v in p[lo:hi + 1, 1, 0, 0]))
