# heatmap.py: generates side-by-side boil and blotch heatmap images (main left, candidate right).
#
# Layout (per the user's rule):
#   Top row:    one frame of main (left) beside one frame of the candidate (right).
#   Bottom row: below each frame, a dark-to-bright heatmap (brighter = more boil / blotch) on a shared scale.
#
# Modes:
#   boil <main.mkv> <cand.mkv> <out.png> [first=500] [last=1000] [vmax=4.0]
#     Top: frame (first+last)//2 of each film (full 1280x720 scaled to 640x360 per side).
#     Bottom: per-pixel RMS deviation from its own centred 61-frame running mean over frames [first, last].
#
#   blotch <main-turn.mkv> <main-ctrl.mkv> <cand-turn.mkv> <cand-ctrl.mkv> <out.png> [frame=10] [w0=5] [w1=15] [vmax=6.0]
#     Crop x 700..1280, y 300..680 (580x380 per side) around the reveal line (x=1011) and revealed region.
#     Top: frame (1140 + frame) of main-turn (left) and cand-turn (right).
#     Bottom: per-pixel RMS of (turn - control) over frames [1140+w0, 1140+w1), showing blotches, seam step, and bias.
#
#   turnboil <main-turn.mkv> <cand-turn.mkv> <out.png> [frame=10] [w0=8] [w1=48] [vmax=2.0]
#     Crop x 700..1280, y 300..680 (580x380 per side).
#     Top: frame (1140 + frame) of main-turn (left) and cand-turn (right).
#     Bottom: per-pixel RMS deviation from its own centred 15-frame running mean over frames [1140+w0, 1140+w1),
#             strictly after the turn (never crossing frame 1140), showing the temporal boil/churn of the young
#             revealed histories beside the calm kept histories.
import subprocess, sys, numpy as np
from PIL import Image, ImageDraw

LUMA = np.array([0.2126, 0.7152, 0.0722], np.float32)

# Perceptually ordered inferno-style LUT: black -> indigo -> crimson -> orange -> bright yellow -> white.
STOPS = np.array([
    [0.00,   0,   0,   4],
    [0.15,  32,  12,  74],
    [0.35, 110,  22, 110],
    [0.55, 187,  55,  84],
    [0.75, 245, 125,  21],
    [0.90, 252, 210,  60],
    [1.00, 255, 255, 235],
], np.float32)

def colormap(values, vmax):
    t = np.clip(values / max(vmax, 1e-6), 0.0, 1.0)
    r = np.interp(t, STOPS[:, 0], STOPS[:, 1])
    g = np.interp(t, STOPS[:, 0], STOPS[:, 2])
    b = np.interp(t, STOPS[:, 0], STOPS[:, 3])
    return np.stack([r, g, b], axis=-1).astype(np.uint8)

def read_frames(path, f_start, f_end, crop=None, step=1):
    # Returns (luma_array [N, H, W], mid_rgb [H, W, 3]) for frames [f_start, f_end).
    p = subprocess.Popen(
        ['ffmpeg', '-v', 'quiet', '-i', path, '-f', 'rawvideo', '-pix_fmt', 'rgb24', '-'],
        stdout=subprocess.PIPE
    )
    lumas = []
    mid_idx = (f_start + f_end) // 2
    mid_rgb = None
    i = 0
    size = 1280 * 720 * 3
    while i < f_end:
        raw = p.stdout.read(size)
        if len(raw) < size:
            break
        if i >= f_start:
            img = np.frombuffer(raw, np.uint8).reshape(720, 1280, 3)
            if crop is not None:
                x0, y0, x1, y1 = crop
                img = img[y0:y1:step, x0:x1:step]
            elif step > 1:
                img = img[::step, ::step]
            if i == mid_idx:
                mid_rgb = img.copy()
            lumas.append(img.astype(np.float32) @ LUMA)
        i += 1
    p.stdout.close()
    p.wait()
    return np.array(lumas, np.float32), mid_rgb

def read_single_rgb(path, frame_idx, crop=None, step=1):
    p = subprocess.Popen(
        ['ffmpeg', '-v', 'quiet', '-i', path, '-vf', f"select='eq(n,{frame_idx})'",
         '-fps_mode', 'passthrough', '-frames:v', '1', '-f', 'rawvideo', '-pix_fmt', 'rgb24', '-'],
        stdout=subprocess.PIPE
    )
    raw = p.stdout.read(1280 * 720 * 3)
    p.stdout.close()
    p.wait()
    img = np.frombuffer(raw, np.uint8).reshape(720, 1280, 3)
    if crop is not None:
        x0, y0, x1, y1 = crop
        img = img[y0:y1:step, x0:x1:step]
    elif step > 1:
        img = img[::step, ::step]
    return img.copy()

def compose_quad(top_l, top_r, bot_l, bot_r, vmax, out_path):
    h, w, _ = top_l.shape
    gap = 4
    bar_h = 20
    canvas = np.full((2 * h + gap + bar_h, 2 * w + gap, 3), 24, dtype=np.uint8)
    canvas[0:h, 0:w] = top_l
    canvas[0:h, w + gap:2 * w + gap] = top_r
    canvas[h + gap:2 * h + gap, 0:w] = bot_l
    canvas[h + gap:2 * h + gap, w + gap:2 * w + gap] = bot_r
    # Draw horizontal colorbar at bottom showing 0 .. vmax display levels.
    bw = 2 * w + gap
    grad = np.linspace(0.0, vmax, bw, dtype=np.float32)[None, :].repeat(bar_h - 4, axis=0)
    canvas[2 * h + gap + 4:, :] = colormap(grad, vmax)
    Image.fromarray(canvas).save(out_path)

mode = sys.argv[1]
if mode == "boil":
    main_p, cand_p, out_p = sys.argv[2], sys.argv[3], sys.argv[4]
    first = int(sys.argv[5]) if len(sys.argv) > 5 else 500
    last = int(sys.argv[6]) if len(sys.argv) > 6 else 1000
    vmax = float(sys.argv[7]) if len(sys.argv) > 7 else 4.0
    k = 61
    half = k // 2
    def boil_map(path):
        a, mid = read_frames(path, first - half, last + half + 1, crop=None, step=2)
        c = np.cumsum(np.pad(a, ((half + 1, half), (0, 0), (0, 0)), mode='edge'), axis=0)
        m = (c[k:] - c[:-k]) / k
        d = (a - m)[half:-half]
        rms_map = np.sqrt((d ** 2).mean(axis=0))
        return mid, rms_map, float(np.sqrt((d ** 2).mean()))
    ml, map_l, rms_l = boil_map(main_p)
    mr, map_r, rms_r = boil_map(cand_p)
    compose_quad(ml, mr, colormap(map_l, vmax), colormap(map_r, vmax), vmax, out_p)
    print(f"boil heatmap {out_p}: main rms={rms_l:.3f} (max={map_l.max():.2f}), cand rms={rms_r:.3f} (max={map_r.max():.2f}), vmax={vmax}")

elif mode == "blotch":
    mt, mc, ct, cc, out_p = sys.argv[2:7]
    f_show = int(sys.argv[7]) if len(sys.argv) > 7 else 10
    w0 = int(sys.argv[8]) if len(sys.argv) > 8 else 5
    w1 = int(sys.argv[9]) if len(sys.argv) > 9 else 15
    vmax = float(sys.argv[10]) if len(sys.argv) > 10 else 6.0
    crop = (700, 300, 1280, 680)
    def diff_map(turn_p, ctrl_p):
        t_arr, _ = read_frames(turn_p, 1140 + w0, 1140 + w1, crop=crop, step=1)
        c_arr, _ = read_frames(ctrl_p, 1140 + w0, 1140 + w1, crop=crop, step=1)
        d = t_arr - c_arr
        rms_map = np.sqrt((d ** 2).mean(axis=0))
        top = read_single_rgb(turn_p, 1140 + f_show, crop=crop, step=1)
        rev = rms_map[80:300, 330:580] # y 380..600, x 1030..1280
        return top, rms_map, float(np.sqrt((rev ** 2).mean()))
    tl, map_l, rms_l = diff_map(mt, mc)
    tr, map_r, rms_r = diff_map(ct, cc)
    compose_quad(tl, tr, colormap(map_l, vmax), colormap(map_r, vmax), vmax, out_p)
    print(f"blotch heatmap {out_p}: main rev_rms={rms_l:.2f}, cand rev_rms={rms_r:.2f}, vmax={vmax}")

elif mode == "turnboil":
    mt, ct, out_p = sys.argv[2:5]
    f_show = int(sys.argv[5]) if len(sys.argv) > 5 else 10
    w0 = int(sys.argv[6]) if len(sys.argv) > 6 else 8
    w1 = int(sys.argv[7]) if len(sys.argv) > 7 else 48
    vmax = float(sys.argv[8]) if len(sys.argv) > 8 else 2.0
    crop = (700, 300, 1280, 680)
    k = 15
    half = k // 2
    # Never read before frame 1141 (the first settled post-turn frame is 1141; 1140 is the turn frame).
    if w0 - half < 1:
        w0 = half + 1
    def tboil_map(turn_p):
        a, _ = read_frames(turn_p, 1140 + w0 - half, 1140 + w1 + half, crop=crop, step=1)
        c = np.cumsum(np.pad(a, ((half + 1, half), (0, 0), (0, 0)), mode='edge'), axis=0)
        m = (c[k:] - c[:-k]) / k
        d = (a - m)[half:-half]
        rms_map = np.sqrt((d ** 2).mean(axis=0))
        top = read_single_rgb(turn_p, 1140 + f_show, crop=crop, step=1)
        rev = rms_map[80:300, 330:580]
        kept = rms_map[80:300, 60:300]
        return top, rms_map, float(np.sqrt((rev ** 2).mean())), float(np.sqrt((kept ** 2).mean()))
    tl, map_l, rms_l, kept_l = tboil_map(mt)
    tr, map_r, rms_r, kept_r = tboil_map(ct)
    compose_quad(tl, tr, colormap(map_l, vmax), colormap(map_r, vmax), vmax, out_p)
    print(f"turnboil heatmap {out_p}: main rev={rms_l:.3f} kept={kept_l:.3f}, cand rev={rms_r:.3f} kept={kept_r:.3f}, vmax={vmax}")
else:
    sys.exit(f"unknown mode {mode}")
