# edgecrop.py <main dir> <b3 dir> <r255> <out prefix>: the 10-90 % width of the door reflection's two side edges per walk
# frame (mean over the reflection's rows; the door's own edges, sharp, sit in the same count), for both arms; then a 3x nearest-neighbour crop of the left side edge at the
# frame where the b3 arm's width most exceeds main's, main left and b3 right, tone mapped as vid.sh (exposure 0.5331,
# Reinhard per channel, gamma 2.2).
import numpy as np, sys
M, B, r, out = sys.argv[1:5]; w, h = 640, 360; k = 0.5331
def load(d, i): return np.nan_to_num(np.fromfile(f'{d}/r{r}/f{i:03d}.raw', dtype=np.float32).reshape(h, w, 4)[:, :, :3])
def lum(a): return a @ np.array([0.2126, 0.7152, 0.0722], np.float32)
def widths(L):
    # Rows of the reflection: the 80 rows above its foot, where the floor reflects the door. The foot row is the first row from the
    # middle down whose centre column drops under half the door's brightness.
    c = w // 2; door = np.median(L[60:150, c - 20:c + 20]); res = []
    foot = next(y for y in range(150, h) if L[y, c] < 0.5 * door)
    for y in range(max(foot - 90, 0), foot - 10):
        row = L[y]; bright = np.median(row[c - 20:c + 20]); dark = np.median(np.r_[row[20:80], row[w - 80:w - 20]])
        if bright - dark < 0.2 * door: continue
        t = (row - dark) / (bright - dark)
        for side in (-1, 1):
            xs = np.arange(c, 0, -1) if side < 0 else np.arange(c, w)
            seq = t[xs]
            try:
                x90 = next(j for j in range(len(seq)) if seq[j] < 0.9); x10 = next(j for j in range(len(seq)) if seq[j] < 0.1)
            except StopIteration: continue
            res.append(x10 - x90)
    return np.mean(res) if res else np.nan, foot
rows = []
for i in range(120):
    (wm, fm), (wb, fb) = widths(lum(load(M, i))), widths(lum(load(B, i)))
    rows.append((i, wm, wb, fm))
with open(out + '-widths.txt', 'w') as f:
    f.write('frame main_px b3_px foot_row\n')
    for i, wm, wb, fm in rows: f.write(f'{i} {wm:.2f} {wb:.2f} {fm}\n')
valid = [x for x in rows if x[0] >= 20 and np.isfinite(x[1]) and np.isfinite(x[2])]
peak = max(valid, key=lambda x: x[2] - x[1])
print('mean main %.2f b3 %.2f over frames 20..119; peak frame %d: main %.2f b3 %.2f' % (
    np.nanmean([x[1] for x in valid]), np.nanmean([x[2] for x in valid]), peak[0], peak[1], peak[2]))
i, foot = peak[0], peak[3]
def tone(a): return (np.clip((a * k) / (1 + a * k), 0, 1) ** (1 / 2.2) * 255 + 0.5).astype(np.uint8)
L = lum(load(M, i)); c = w // 2
left = next(x for x in range(c, 0, -1) if L[foot - 40, x] < 0.5 * np.median(L[foot - 40, c - 20:c + 20]))
x0, y0 = max(left - 40, 0), max(foot - 100, 0); cw, ch = 80, 110
crops = [tone(load(d, i))[y0:y0 + ch, x0:x0 + cw].repeat(3, 0).repeat(3, 1) for d in (M, B)]
gap = np.full((ch * 3, 6, 3), 255, np.uint8)
img = np.concatenate([crops[0], gap, crops[1]], 1)
with open(out + f'-f{i:03d}.ppm', 'wb') as f:
    f.write(f'P6 {img.shape[1]} {img.shape[0]} 255\n'.encode()); f.write(img.tobytes())
print(out + f'-f{i:03d}.ppm', 'crop x', x0, 'y', y0, 'size', cw, ch)
