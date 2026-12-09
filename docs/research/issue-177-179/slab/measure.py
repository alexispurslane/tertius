# measure.py <tag>...: hard edge counts of the blind maps (whole frame and crops) and the walk shadow's luma edges.
import sys, numpy as np
sys.path.insert(0, sys.argv[0].rsplit('/', 1)[0])
import maps
from PIL import Image
S = sys.argv[0].rsplit('/', 1)[0] + '/ds'
CROPS = {'cabin': [('roof', 840, 0, 1120, 300)], 'seat': [('seat', 1040, 520, 1280, 720)], 'walk': [('shadow', 492, 573, 772, 720)]}
for tag in sys.argv[1:]:
    out = [tag]
    for scene, crops in CROPS.items():
        a = np.fromfile(f'{S}/{tag}-{scene}.bin', dtype=np.float32).reshape(-1, 4)
        w = int(a[0, 3]); W, H = Image.open(f'{S}/{tag}-{scene}.png').size; h = round(H * w / W)
        bl, lu, tr = maps.load_map(f'{S}/{tag}-{scene}.bin', w, h)
        out.append(f'{scene} {w}x{h} edges {maps.hard_edges(bl)}')
        for name, x0, y0, x1, y1 in crops:
            k = w / W
            sl = (slice(int(y0 * k), int(y1 * k)), slice(int(x0 * k), int(x1 * k)))
            out.append(f'{name}: blind>1/2 {(bl[sl] > 0.5).sum()} edges {maps.hard_edges(bl[sl])} luma rel edges {maps.rel_edges(lu[sl], tr[sl])}')
    print(' | '.join(out))
