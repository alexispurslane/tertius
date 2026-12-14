"""Boil heatmap and stats across noise seeds against each pixel's centered running mean.

Usage:
  boil_heatmap.py <out.png> <title> <first> <last> <window> <main_dir> <branch_dir> [mask.npz]

<main_dir> and <branch_dir> each contain seed-0.mkv, seed-37.mkv, seed-101.mkv, seed-211.mkv, seed-503.mkv.
Layout:
  Top row:    one frame of main (left) beside one frame of branch (right), each at its own settled exposure.
  Bottom row: below each, the map of every pixel's RMS deviation from its own centered running mean
              (averaged across the five seeds; brighter means more boil, shared scale).
"""
import os
import subprocess
import sys
import numpy as np
from PIL import Image, ImageDraw, ImageFont

SEEDS = [0, 37, 101, 211, 503]


def probe_size(path):
    out = subprocess.check_output(
        ["ffprobe", "-v", "error", "-select_streams", "v:0",
         "-show_entries", "stream=width,height", "-of", "csv=s=x:p=0", path],
        text=True,
    ).strip()
    w, h = out.split("x")
    return int(w), int(h)


def load_luma_and_mid(path, first, last, half_win):
    w, h = probe_size(path)
    p = subprocess.Popen(
        ["ffmpeg", "-v", "error", "-i", path, "-f", "rawvideo", "-pix_fmt", "rgb24", "-"],
        stdout=subprocess.PIPE,
    )
    luma_frames = []
    mid_rgb = None
    mid_idx = (first + last) // 2
    stride = w * h * 3
    i = 0
    lum_w = np.array([0.2126, 0.7152, 0.0722], dtype=np.float32)
    while True:
        b = p.stdout.read(stride)
        if len(b) < stride:
            break
        if first - half_win <= i <= last + half_win:
            rgb = np.frombuffer(b, np.uint8).reshape(h, w, 3)
            if i == mid_idx:
                mid_rgb = rgb.copy()
            luma_frames.append(rgb.astype(np.float32) @ lum_w)
        i += 1
    p.wait()
    return np.asarray(luma_frames, dtype=np.float32), mid_rgb


def boil_map(frames, half_win):
    k = 2 * half_win + 1
    c = np.cumsum(np.pad(frames, ((half_win + 1, half_win), (0, 0), (0, 0)), mode="edge"), axis=0)
    mean = (c[k:] - c[:-k]) / float(k)
    dev = (frames - mean)[half_win:-half_win]
    # Per-pixel RMS deviation over the measured frames (in 0..255 display gray levels).
    pix_rms = np.sqrt(np.mean(dev * dev, axis=0))
    frame_rms = float(np.sqrt(np.mean(dev * dev)))
    frame_p99 = float(np.mean(np.percentile(np.abs(dev).reshape(len(dev), -1), 99, axis=1)))
    return pix_rms, frame_rms, frame_p99, dev


def inferno_rgb(norm):
    """Perceptual black-purple-orange-yellow-white colormap (brighter = more boil)."""
    x = np.clip(norm, 0.0, 1.0)
    stops = np.array([
        [0.00, 0.00, 0.00],
        [0.18, 0.04, 0.35],
        [0.57, 0.14, 0.40],
        [0.88, 0.35, 0.15],
        [0.99, 0.73, 0.15],
        [1.00, 0.99, 0.82],
    ], dtype=np.float32)
    pos = np.linspace(0.0, 1.0, len(stops))
    r = np.interp(x, pos, stops[:, 0])
    g = np.interp(x, pos, stops[:, 1])
    b = np.interp(x, pos, stops[:, 2])
    return (np.stack([r, g, b], axis=-1) * 255.0 + 0.5).astype(np.uint8)


def analyze_tree(label, folder, first, last, half_win, mask):
    maps = []
    mid_rgb = None
    rows = []
    for seed in SEEDS:
        path = os.path.join(folder, f"seed-{seed}.mkv")
        frames, mid = load_luma_and_mid(path, first, last, half_win)
        if mid_rgb is None:
            mid_rgb = mid
        pmap, rms, p99, dev = boil_map(frames, half_win)
        maps.append(pmap)
        extra = ""
        if mask is not None:
            mdev = dev[:, mask]
            mrms = float(np.sqrt(np.mean(mdev * mdev)))
            mp99 = float(np.mean(np.percentile(np.abs(mdev), 99, axis=1)))
            extra = f"  pane_rms={mrms:.3f} pane_p99={mp99:.2f}"
        rows.append((seed, rms, p99, extra))
    mean_map = np.mean(maps, axis=0)
    print(f"=== {label} ===")
    for seed, rms, p99, extra in rows:
        print(f"  seed {seed:3d}: full_rms={rms:.3f} full_p99={p99:.2f}{extra}")
    mean_rms = float(np.mean([r[1] for r in rows]))
    mean_p99 = float(np.mean([r[2] for r in rows]))
    if mask is not None:
        pane_map_rms = float(np.sqrt(np.mean(mean_map[mask] ** 2)))
        print(f"  MEAN 5 seeds: full_rms={mean_rms:.3f} full_p99={mean_p99:.2f}  pane_map_rms={pane_map_rms:.3f}")
    else:
        print(f"  MEAN 5 seeds: full_rms={mean_rms:.3f} full_p99={mean_p99:.2f}")
    return mid_rgb, mean_map, mean_rms, mean_p99


def main():
    out_png = sys.argv[1]
    title = sys.argv[2]
    first, last, win = int(sys.argv[3]), int(sys.argv[4]), int(sys.argv[5])
    main_dir, branch_dir = sys.argv[6], sys.argv[7]
    mask = None
    if len(sys.argv) > 8 and sys.argv[8]:
        mask = np.load(sys.argv[8])["mask"]
    half_win = win // 2

    m_rgb, m_map, m_rms, m_p99 = analyze_tree("main", main_dir, first, last, half_win, mask)
    b_rgb, b_map, b_rms, b_p99 = analyze_tree("branch", branch_dir, first, last, half_win, mask)

    # Shared colormap ceiling: 99.5th percentile across both maps (at least 2.0 gray levels) so subtle boil stays visible.
    vmax = float(max(2.0, np.percentile(np.concatenate([m_map.ravel(), b_map.ravel()]), 99.5)))
    vmax = round(vmax * 2.0) / 2.0
    print(f"Heatmap shared scale: 0.0 to {vmax:.1f} gray levels (RMS deviation from {win}-frame running mean)")

    # Downscale to 960x540 per tile if 1920x1080 so the 2x2 figure is crisp 1920x1140.
    th, tw = m_rgb.shape[:2]
    if tw > 960:
        tw, th = tw // 2, th // 2
    def to_tile(arr):
        return Image.fromarray(arr).resize((tw, th), Image.Resampling.LANCZOS)

    pad = 8
    header = 34
    bar_h = 36
    W = tw * 2 + pad * 3
    H = header + th * 2 + pad * 3 + bar_h
    canvas = Image.new("RGB", (W, H), (18, 18, 22))
    draw = ImageDraw.Draw(canvas)
    try:
        font = ImageFont.truetype("/run/current-system/sw/share/X11/fonts/DejaVuSans.ttf", 18)
    except Exception:
        font = ImageFont.load_default()

    draw.text((pad, 7), f"{title} — main (left, RMS {m_rms:.2f}, p99 {m_p99:.2f}) vs branch (right, RMS {b_rms:.2f}, p99 {b_p99:.2f})", fill=(235, 235, 235), font=font)

    canvas.paste(to_tile(m_rgb), (pad, header))
    canvas.paste(to_tile(b_rgb), (pad * 2 + tw, header))
    canvas.paste(to_tile(inferno_rgb(m_map / vmax)), (pad, header + th + pad))
    canvas.paste(to_tile(inferno_rgb(b_map / vmax)), (pad * 2 + tw, header + th + pad))

    # Colorbar at bottom
    bx0, bx1 = pad + 180, W - pad - 180
    by0, by1 = header + th * 2 + pad * 2 + 6, H - 10
    grad = np.linspace(0.0, 1.0, bx1 - bx0, dtype=np.float32)[None, :]
    bar_img = Image.fromarray(np.repeat(inferno_rgb(grad), by1 - by0, axis=0))
    canvas.paste(bar_img, (bx0, by0))
    draw.text((pad, by0 - 2), "0.0 levels", fill=(220, 220, 220), font=font)
    draw.text((bx1 + 10, by0 - 2), f"{vmax:.1f}+ levels (RMS)", fill=(220, 220, 220), font=font)

    canvas.save(out_png)
    print(f"Wrote {out_png}")


if __name__ == "__main__":
    main()
