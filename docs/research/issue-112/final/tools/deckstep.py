# deckstep.py <readout tool folder> <distance picture> <normals picture> <readout base> <readout new> <still base> <still new>
# The deck floor's step across the hand-over band, with the diffuse and the specular part of the indirect light apart.
#   step                display level (Rec. 709 luma, 0 to 255) at 7.5 to 8 m minus the level at 6 to 6.5 m, from the stills.
#   diffuse, specular   median of the composite's indirect light at 7.5 to 8 m over the median at 6 to 6.5 m. 1 is no step.
# A readout holds (diffuse, specular, total), each 0.5 + (log2(luminance) - 3.25) / 16, at --exposure 0 with bloom off.
import sys, numpy as np
from PIL import Image
sys.path.insert(0, sys.argv[1])
from readout import decode
dist, norm = decode(sys.argv[2])[..., 2] * 32, decode(sys.argv[3])[..., :2] * 2 - 1
h, w = dist.shape
if norm.shape[:2] != (h, w):
    norm = np.dstack([np.asarray(Image.fromarray(norm[..., i].astype('float32')).resize((w, h), Image.NEAREST)) for i in range(2)])
yy, xx = np.mgrid[0:h, 0:w]
floor = (np.abs(norm - np.array((1., 0.))).max(2) < .15) & (yy > h * .45)
lin = lambda x: 2 ** ((x - .5) * 16 + 3.25)
ro = [lin(decode(p)) for p in sys.argv[4:6]]
st = [np.asarray(Image.open(p).convert('RGB').resize((w, h), Image.BOX), float) @ np.array([.2126, .7152, .0722]) for p in sys.argv[6:8]]
for lo in (0, .2, .4, .6, .8):
    m = floor & (xx >= lo * w) & (xx < (lo + .2) * w)
    near, far = m & (np.abs(dist - 6.25) < .25), m & (np.abs(dist - 7.75) < .25)
    if min(near.sum(), far.sum()) < 60: continue
    print(f'{lo:.1f}-{lo + .2:.1f} of the width, {near.sum()} and {far.sum()} pixels', *(
        f'| {n}: step {np.median(s[far]) - np.median(s[near]):+5.1f} diffuse {np.median(r[far, 0]) / np.median(r[near, 0]):.2f} specular {np.median(r[far, 1]) / np.median(r[near, 1]):.2f}'
        for n, r, s in zip(('base', 'new'), ro, st)))
