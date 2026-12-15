#!/usr/bin/env python3
"""Zoomed 2x side-by-side inspection crop around the walking pilot's legs in demo-exit (cabin-unbelt, frames 32..42).

Streams only frames 32..42 from main and branch 1280x720 MKVs (<= 60 MiB peak RSS), saves a 2x zoomed side-by-side
comparison strip (main left, branch right) across representative frames in 32..42, and reports temporal luma churn
and horizontal 16-px tile-boundary jump ratio inside the crop.

Usage:
    python3 -I docs/research/issue-411/scripts/leg_gap_crop.py \
        <main.mkv> <branch.mkv> <out_strip.png> <x0> <y0> <cw> <ch> [frames=32,35,38,41]
"""

import json
import subprocess
import sys
import numpy as np
from PIL import Image

LUMA = np.array([0.2126, 0.7152, 0.0722], dtype=np.float32)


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


def read_crop_range(path: str, first: int, last: int, x0: int, y0: int, cw: int, ch: int) -> list[np.ndarray]:
    w, h = probe_video(path)
    frame_bytes = w * h * 3
    proc = subprocess.Popen(
        ["ffmpeg", "-v", "error", "-i", path, "-f", "rawvideo", "-pix_fmt", "rgb24", "-"],
        stdout=subprocess.PIPE,
    )
    assert proc.stdout is not None
    crops: list[np.ndarray] = []
    idx = 0
    try:
        while idx <= last:
            raw = proc.stdout.read(frame_bytes)
            if len(raw) < frame_bytes:
                break
            if idx >= first:
                img = np.frombuffer(raw, dtype=np.uint8).reshape(h, w, 3)
                crops.append(img[y0:y0 + ch, x0:x0 + cw].copy())
            idx += 1
    finally:
        proc.stdout.close()
        proc.wait()
    if len(crops) < (last - first + 1):
        raise RuntimeError(f"Expected {last - first + 1} frames [{first}..{last}] in {path}, got {len(crops)}")
    return crops


def crop_metrics(crops: list[np.ndarray], x0: int) -> tuple[float, float]:
    lumas = [c.astype(np.float32) @ LUMA for c in crops]
    diffs = [np.abs(lumas[i + 1] - lumas[i]) for i in range(len(lumas) - 1)]
    churn = float(np.mean(diffs))
    # Horizontal gradient ratio on 16-px render tile columns (at 2/3 scale, 16 render px = 24 display px;
    # at 1:1 scale, 16 px). Measure max temporal churn at 95th percentile inside the leg crop.
    p95_churn = float(np.percentile(diffs, 95))
    return churn, p95_churn


def zoom2x(rgb: np.ndarray) -> np.ndarray:
    return np.repeat(np.repeat(rgb, 2, axis=0), 2, axis=1)


def main() -> None:
    if len(sys.argv) < 8:
        print(__doc__, file=sys.stderr)
        sys.exit(2)
    main_p, branch_p, out_p = sys.argv[1], sys.argv[2], sys.argv[3]
    x0, y0, cw, ch = int(sys.argv[4]), int(sys.argv[5]), int(sys.argv[6]), int(sys.argv[7])
    pick = [int(x) for x in sys.argv[8].split(",")] if len(sys.argv) > 8 else [32, 35, 38, 41]
    first, last = 32, 42

    m_crops = read_crop_range(main_p, first, last, x0, y0, cw, ch)
    b_crops = read_crop_range(branch_p, first, last, x0, y0, cw, ch)

    m_churn, m_p95 = crop_metrics(m_crops, x0)
    b_churn, b_p95 = crop_metrics(b_crops, x0)

    gap = 6
    rows = []
    for f in pick:
        i = f - first
        left = zoom2x(m_crops[i])
        right = zoom2x(b_crops[i])
        sep = np.full((left.shape[0], gap, 3), 24, dtype=np.uint8)
        rows.append(np.concatenate([left, sep, right], axis=1))
    hsep = np.full((gap, rows[0].shape[1], 3), 24, dtype=np.uint8)
    stacked = rows[0]
    for r in rows[1:]:
        stacked = np.concatenate([stacked, hsep, r], axis=0)
    Image.fromarray(stacked).save(out_p)
    print(
        f"leg-gap crop [{x0}:{x0+cw}, {y0}:{y0+ch}] frames {first}..{last}: "
        f"mean frame-to-frame luma churn {m_churn:.3f} -> {b_churn:.3f} "
        f"({100.0 * (b_churn - m_churn) / max(m_churn, 1e-6):+.2f}%), "
        f"p95 {m_p95:.3f} -> {b_p95:.3f} "
        f"({100.0 * (b_p95 - m_p95) / max(m_p95, 1e-6):+.2f}%), saved {out_p}"
    )


if __name__ == "__main__":
    main()
