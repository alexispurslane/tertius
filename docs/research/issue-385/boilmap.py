# boilmap.py <out.png> <title> <name>=<dir> <name>=<dir> [--raw WxH] [--crop y0:y1,x0:x1] [--window N]
# Boil map of each tree's frames: each pixel's 3 x 3 blurred display level (0..255, sRGB) less its centred running mean
# over N frames (default 31), RMS over the frames whose window is whole. A film's frames are seed-distinct draws.
# Top row: one frame of each tree (the middle frame). Below: each tree's map on one shared scale, brighter means more
# boil. The numbers under each map: the mean of the map over the picture as a share of the mean level, its 99th
# percentile and its largest pixel, in levels. Raw frames (float32 RGBA HDR) show as x / (1 + x), sRGB.
import sys, glob, os, numpy as np
from PIL import Image, ImageDraw
from scipy.ndimage import uniform_filter, uniform_filter1d

args = sys.argv[1:]
out, title = args[0], args[1]
trees = [a.split('=', 1) for a in args[2:] if '=' in a and not a.startswith('--')]
opt = {args[i]: args[i + 1] for i in range(len(args) - 1) if args[i].startswith('--')}
raw = opt.get('--raw')
window = int(opt.get('--window', '31'))
crop = opt.get('--crop')


def display(path):
    if raw:
        w, h = map(int, raw.split('x'))
        x = np.nan_to_num(np.fromfile(path, dtype=np.float32).reshape(h, w, 4))[..., :3]
        d = x / (1 + x)
        d = np.where(d <= 0.0031308, 12.92 * d, 1.055 * np.power(np.clip(d, 0, 1), 1 / 2.4) - 0.055)
        return np.clip(d, 0, 1) * 255
    return np.asarray(Image.open(path).convert('RGB'), dtype=np.float32)


def heat(v):
    # black, purple, orange, yellow, white
    stops = np.array([[0, 0, 0], [80, 20, 120], [220, 80, 40], [250, 200, 40], [255, 255, 255]], np.float32)
    t = np.clip(v, 0, 1) * (len(stops) - 1)
    i = np.minimum(t.astype(int), len(stops) - 2)
    f = (t - i)[..., None]
    return (stops[i] * (1 - f) + stops[i + 1] * f).astype(np.uint8)


maps, frames, notes = [], [], []
for name, d in trees:
    paths = sorted(glob.glob(f'{d}/*.raw' if raw else f'{d}/*.png'))
    paths = [p for p in paths if os.path.basename(p).startswith('f') or not raw]
    rgb = np.stack([display(p) for p in paths])
    if crop:
        (y0, y1), (x0, x1) = [tuple(map(int, s.split(':'))) for s in crop.split(',')]
        rgb = rgb[:, y0:y1, x0:x1]
    lum = rgb @ np.array([0.2126, 0.7152, 0.0722], np.float32)
    lum = uniform_filter(lum, size=(1, 3, 3), mode='nearest')
    run = uniform_filter1d(lum, window, axis=0, mode='nearest')
    h = window // 2
    dev = (lum - run)[h:len(lum) - h]
    m = np.sqrt((dev ** 2).mean(0))
    maps.append(m)
    frames.append(rgb[len(rgb) // 2].astype(np.uint8))
    notes.append(f'{name}: mean {m.mean() / max(lum[h:len(lum) - h].mean(), 1e-6):.4f} of the level, '
                 f'p99 {np.percentile(m, 99):.2f}, max {m.max():.1f} levels ({len(paths)} frames)')
scale = max(np.percentile(m, 99.5) for m in maps) or 1.0
gap = 8
H, W = frames[0].shape[:2]
canvas = Image.new('RGB', (len(trees) * W + (len(trees) - 1) * gap, 2 * H + gap + 70), (24, 24, 24))
draw = ImageDraw.Draw(canvas)
draw.text((6, 4), f'{title}. Top: middle frame. Bottom: boil map, RMS deviation from the running mean of {window} '
          f'frames; white = {scale:.1f} levels or more', fill=(230, 230, 230))
for i, (f, m) in enumerate(zip(frames, maps)):
    x = i * (W + gap)
    canvas.paste(Image.fromarray(f), (x, 22))
    canvas.paste(Image.fromarray(heat(m / scale)), (x, 22 + H + gap))
    draw.text((x + 4, 2 * H + gap + 28), notes[i], fill=(230, 230, 230))
canvas.save(out)
print('\n'.join(notes))
