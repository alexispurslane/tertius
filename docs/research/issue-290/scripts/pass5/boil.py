# boil.py <boil dir> <main tree> <branch tree>: the boil of the doorway foot, the band where the doorway's reflection
# fades into the floor (FootBandOf in GlossyFloorRenderTests.cs), against each pixel's own mean over seed-distinct frames.
#   still: the eye holds at walk frame 56's pose for 180 frames. Each pixel (3 x 3 box-blurred, and unblurred) departs
#          from its centred running mean over 61 frames; RMS over the band and frames 30..149, per seed, over the
#          plateau (the mean of the band columns' brightest light).
#   walk:  frames 30..56 of the walk. Each pixel departs from its mean over the five seeds at the same frame (sample SD,
#          n - 1); RMS over the band, mean over frames, over the plateau.
# The band comes from main's mean light, so both trees measure the same pixels.
import sys, numpy as np
from scipy.ndimage import uniform_filter1d, uniform_filter
H, W = 360, 640
SEEDS = (0, 37, 101, 211, 503)
INSET, LEAST, MOST = 6, 0.15, 0.85
root, trees = sys.argv[1], sys.argv[2:4]
def load(t, r, s, name): return np.nan_to_num(np.fromfile(f'{root}/{t}/r{r}/s{s}/{name}.raw', dtype=np.float32).reshape(H, W))
def meta(t, r):
    m = {}
    for line in open(f'{root}/{t}/r{r}/meta.txt'):
        f, a, b, top = map(int, line.split())
        m[f] = (a, b, top)
    return m
def band_of(settled, a, b, top):
    band = np.zeros((H, W), bool)
    peaks = []
    for x in range(a + INSET, b - INSET + 1):
        col = settled[top:, x]
        p = col.max()
        band[top:, x] = (col > LEAST * p) & (col < MOST * p)
        peaks.append(p)
    return band, float(np.mean(peaks))
for r in (51, 64, 77):
    mt = meta(trees[0], r)
    a, b, top = mt[56]
    stills = {t: {s: np.stack([load(t, r, s, f's{i:04d}') for i in range(180)]) for s in SEEDS} for t in trees}
    mainmean = np.mean([stills[trees[0]][s].mean(0) for s in SEEDS], 0)
    band, plateau = band_of(mainmean, a, b, top)
    print(f'roughness {r / 255:.2f}: band {band.sum()} px, plateau {plateau:.3f}')
    for blur in (3, 1):
        row = []
        for t in trees:
            per = []
            for s in SEEDS:
                v = stills[t][s]
                if blur > 1:
                    v = uniform_filter(v, size=(1, blur, blur), mode='nearest')
                run = uniform_filter1d(v, size=61, axis=0, mode='nearest')
                dev = (v - run)[30:150][:, band]
                per.append(np.sqrt((dev ** 2).mean()) / plateau)
            row.append((t, np.mean(per), per))
        for t, m, per in row:
            print(f'  still boil, {"3x3 blurred" if blur > 1 else "unblurred  "} {t:12s} {m:.4f}  seeds ' + ' '.join(f'{x:.4f}' for x in per))
    del stills
    walks = {t: {s: {f: load(t, r, s, f'w{f:04d}') for f in range(30, 57)} for s in SEEDS} for t in trees}
    for blur in (3, 1):
        for t in trees:
            vals = []
            for f in range(30, 57):
                a, b, top = mt[f]
                ref = np.mean([walks[trees[0]][s][f] for s in SEEDS], 0)
                bd, pl = band_of(ref, a, b, top)
                st = np.stack([walks[t][s][f] for s in SEEDS])
                if blur > 1:
                    st = uniform_filter(st, size=(1, blur, blur), mode='nearest')
                sd = st.std(0, ddof=1)[bd]
                vals.append(np.sqrt((sd ** 2).mean()) / pl)
            print(f'  walk seed spread, {"3x3 blurred" if blur > 1 else "unblurred  "} {t:12s} {np.mean(vals):.4f}')
