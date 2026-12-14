# boilwalk.py <boil root> <main name> <variant name>...: the doorway foot's walk spread over the seeds (boil.py's walk
# measure): frames 30..56, each pixel's sample SD over the five seeds at the same frame, RMS over the foot band of main's
# five-seed mean, over the band's plateau, mean over frames; 3 x 3 blurred and unblurred.
import sys, numpy as np
from scipy.ndimage import uniform_filter
H, W = 360, 640
SEEDS = (0, 37, 101, 211, 503)
INSET, LEAST, MOST = 6, 0.15, 0.85
root, main, variants = sys.argv[1], sys.argv[2], sys.argv[3:]
def load(t, r, s, f): return np.nan_to_num(np.fromfile(f'{root}/{t}/r{r}/s{s}/w{f:04d}.raw', dtype=np.float32).reshape(H, W))
def meta(t, r): return {int(l.split()[0]): tuple(map(int, l.split()[1:])) for l in open(f'{root}/{t}/r{r}/meta.txt')}
def band_of(ref, a, b, top):
    band = np.zeros((H, W), bool); peaks = []
    for x in range(a + INSET, b - INSET + 1):
        col = ref[top:, x]; p = col.max()
        band[top:, x] = (col > LEAST * p) & (col < MOST * p); peaks.append(p)
    return band, float(np.mean(peaks))
for r in (51, 64, 77):
    mt = meta(main, r)
    walks = {t: {s: {f: load(t, r, s, f) for f in range(30, 57)} for s in SEEDS} for t in [main] + variants}
    for blur in (3, 1):
        line = []
        for t in [main] + variants:
            vals = []
            for f in range(30, 57):
                bd, pl = band_of(np.mean([walks[main][s][f] for s in SEEDS], 0), *mt[f])
                st = np.stack([walks[t][s][f] for s in SEEDS])
                if blur > 1:
                    st = uniform_filter(st, size=(1, blur, blur), mode='nearest')
                vals.append(np.sqrt((st.std(0, ddof=1)[bd] ** 2).mean()) / pl)
            line.append(f'{t} {np.mean(vals):.4f}')
        print(f'roughness {r / 255:.2f} walk spread {"3x3" if blur > 1 else "1x1"}: ' + ', '.join(line))
