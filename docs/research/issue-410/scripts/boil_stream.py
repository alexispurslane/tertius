#!/usr/bin/env python3
"""Streaming 61-frame running-mean boil analysis and side-by-side heatmap generator (#410).

Streams one film at a time through a fixed 61-frame float32 luma ring buffer (<= 250 MiB RSS even at 1280x720),
computes per-pixel RMS deviation from the centered 61-frame running mean over interior frames, prints numeric summary
metrics (mean RMS boil, p95 RMS boil, frame count), and writes a 4-panel quad PNG (main frame top-left, branch frame
top-right, main boil heatmap bottom-left, branch boil heatmap bottom-right, shared inferno scale bar).

Usage:
    python3 -I docs/research/issue-410/scripts/boil_stream.py \\
        <main.mkv> <branch.mkv> <out.png> [vmax=4.0] [step=2] [first=0] [last=-1]
"""

import json
import subprocess
import sys
import numpy as np
from PIL import Image

LUMA = np.array([0.2126, 0.7152, 0.0722], dtype=np.float32)

# Perceptually ordered inferno-style LUT matching docs/research/issue-377/scripts/heatmap.py.
STOPS = np.array([
    [0.00,   0,   0,   4],
    [0.15,  32,  12,  74],
    [0.35, 110,  22, 110],
    [0.55, 187,  55,  84],
    [0.75, 245, 125,  21],
    [0.90, 252, 210,  60],
    [1.00, 255, 255, 235],
], dtype=np.float32)

WINDOW = 61
HALF = WINDOW // 2


def probe_video(path: str) -> tuple[int, int]:
    out = subprocess.check_output(
        [
            "ffprobe",
            "-v", "error",
            "-select_streams", "v:0",
            "-show_entries", "stream=width,height",
            "-of", "json",
            path,
        ],
        text=True,
    )
    stream = json.loads(out)["streams"][0]
    return int(stream["width"]), int(stream["height"])


def colormap(values: np.ndarray, vmax: float) -> np.ndarray:
    t = np.clip(values / max(vmax, 1e-6), 0.0, 1.0)
    r = np.interp(t, STOPS[:, 0], STOPS[:, 1])
    g = np.interp(t, STOPS[:, 0], STOPS[:, 2])
    b = np.interp(t, STOPS[:, 0], STOPS[:, 3])
    return np.stack([r, g, b], axis=-1).astype(np.uint8)


def stream_boil(path: str, step: int, first: int, last: int) -> tuple[np.ndarray, np.ndarray, int]:
    """Stream one video through a bounded 61-frame float32 ring buffer."""
    w, h = probe_video(path)
    sw, sh = (w + step - 1) // step, (h + step - 1) // step
    frame_bytes = w * h * 3

    ring = np.zeros((WINDOW, sh, sw), dtype=np.float32)
    win_sum = np.zeros((sh, sw), dtype=np.float64)
    sq_sum = np.zeros((sh, sw), dtype=np.float64)
    count = 0
    mid_rgb = None

    proc = subprocess.Popen(
        ["ffmpeg", "-v", "error", "-i", path, "-f", "rawvideo", "-pix_fmt", "rgb24", "-"],
        stdout=subprocess.PIPE,
    )
    assert proc.stdout is not None

    idx = 0
    window_start = max(0, first - HALF)
    window_end = last + HALF + 1 if last >= 0 else None
    filled = 0
    samples_seen = 0
    mid_target = (first + last) // 2 if last >= 0 else None

    try:
        while True:
            raw = proc.stdout.read(frame_bytes)
            if len(raw) < frame_bytes:
                break
            if window_end is not None and idx >= window_end:
                break
            if idx >= window_start:
                img = np.frombuffer(raw, dtype=np.uint8).reshape(h, w, 3)[::step, ::step]
                luma = img.astype(np.float32) @ LUMA

                slot = filled % WINDOW
                if filled >= WINDOW:
                    win_sum -= ring[slot]
                ring[slot] = luma
                win_sum += luma
                filled += 1

                if filled >= WINDOW:
                    center_idx = idx - HALF
                    center_slot = (filled - 1 - HALF) % WINDOW
                    if center_idx >= first and (last < 0 or center_idx <= last):
                        mean = win_sum / float(WINDOW)
                        diff = ring[center_slot].astype(np.float64) - mean
                        sq_sum += diff * diff
                        count += 1
                    samples_seen += 1

                if mid_target is not None:
                    if idx == mid_target:
                        mid_rgb = img.copy()
                elif filled == WINDOW + HALF or mid_rgb is None:
                    mid_rgb = img.copy()
            idx += 1
    finally:
        proc.stdout.close()
        proc.wait()

    if count == 0:
        raise RuntimeError(f"Not enough frames in {path} for 61-frame running mean (saw {idx} frames)")
    if mid_rgb is None:
        raise RuntimeError(f"Failed to capture middle RGB frame from {path}")

    rms = np.sqrt(sq_sum / float(count)).astype(np.float32)
    return rms, mid_rgb, count


def compose_quad(top_l: np.ndarray, top_r: np.ndarray, bot_l: np.ndarray, bot_r: np.ndarray, vmax: float, out_path: str) -> None:
    h, w, _ = top_l.shape
    gap = 4
    bar_h = 20
    canvas = np.full((2 * h + gap + bar_h, 2 * w + gap, 3), 24, dtype=np.uint8)
    canvas[0:h, 0:w] = top_l
    canvas[0:h, w + gap:2 * w + gap] = top_r
    canvas[h + gap:2 * h + gap, 0:w] = bot_l
    canvas[h + gap:2 * h + gap, w + gap:2 * w + gap] = bot_r
    bw = 2 * w + gap
    grad = np.linspace(0.0, vmax, bw, dtype=np.float32)[None, :].repeat(bar_h - 4, axis=0)
    canvas[2 * h + gap + 4:, :] = colormap(grad, vmax)
    Image.fromarray(canvas).save(out_path)


def main() -> None:
    if len(sys.argv) < 4:
        print(__doc__, file=sys.stderr)
        sys.exit(2)
    main_p, branch_p, out_p = sys.argv[1], sys.argv[2], sys.argv[3]
    vmax = float(sys.argv[4]) if len(sys.argv) > 4 else 4.0
    step = int(sys.argv[5]) if len(sys.argv) > 5 else 2
    first = int(sys.argv[6]) if len(sys.argv) > 6 else 0
    last = int(sys.argv[7]) if len(sys.argv) > 7 else -1

    m_rms, m_mid, m_n = stream_boil(main_p, step, first, last)
    b_rms, b_mid, b_n = stream_boil(branch_p, step, first, last)

    compose_quad(m_mid, b_mid, colormap(m_rms, vmax), colormap(b_rms, vmax), vmax, out_p)

    m_mean = float(m_rms.mean())
    b_mean = float(b_rms.mean())
    m_p95 = float(np.percentile(m_rms, 95))
    b_p95 = float(np.percentile(b_rms, 95))
    delta_pct = 100.0 * (b_mean - m_mean) / max(m_mean, 1e-6)
    p95_pct = 100.0 * (b_p95 - m_p95) / max(m_p95, 1e-6)
    print(
        f"boil ({m_n}/{b_n} interior frames, vmax={vmax:.2f}): "
        f"mean {m_mean:.4f} -> {b_mean:.4f} ({delta_pct:+.2f}%), "
        f"p95 {m_p95:.4f} -> {b_p95:.4f} ({p95_pct:+.2f}%), saved {out_p}"
    )


if __name__ == "__main__":
    main()
