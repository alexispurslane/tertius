#!/usr/bin/env python3
"""Streaming floor-spot, rail-flash, and 2x zoomed consecutive-frame strip generator (#417).

Streams one MKV at a time through ffmpeg rawvideo (peak RSS < 200 MiB) to compute:
- surface: lower-center floor (x=480..800, y=580..710) max_d2 and mean_d2, plus full-floor 4x8 macroblock
  (x=200..1080, y=500..710) max_d2 and p95_d2, over frames 0..49 and all frames.
- rail: right yellow handrail (x=750..940, y=385..412) max_d1, p995_d1, and max_val, over frames 0..49 and all frames.
- strip: 2x nearest-zoomed consecutive-frame comparison strip (main top row vs branch bottom row).
"""

import json
import subprocess
import sys
import numpy as np
from PIL import Image

LUMA = np.array([0.2126, 0.7152, 0.0722], dtype=np.float32)


def probe_wh(path: str) -> tuple[int, int]:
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
    s = json.loads(out)["streams"][0]
    return int(s["width"]), int(s["height"])


def summarize_surface(lc_means: list[float], mb_means: list[np.ndarray], count: int) -> str:
    n = min(count, len(lc_means))
    lc = np.array(lc_means[:n], dtype=np.float64)
    lc_d2 = np.abs(lc[2:] - 2.0 * lc[1:-1] + lc[:-2])
    mb = np.array(mb_means[:n], dtype=np.float64)
    mb_d2 = np.abs(mb[2:] - 2.0 * mb[1:-1] + mb[:-2])
    return (
        f"({n}f) lower_center mean={lc.mean():.2f} max_d2={lc_d2.max():.2f} mean_d2={lc_d2.mean():.2f} | "
        f"floor_4x8 max_d2={mb_d2.max():.2f} p95_d2={np.percentile(mb_d2, 95):.2f}"
    )


def analyze_surface(path: str, label: str) -> None:
    w, h = probe_wh(path)
    fb = w * h * 3
    proc = subprocess.Popen(
        ["ffmpeg", "-v", "error", "-i", path, "-f", "rawvideo", "-pix_fmt", "rgb24", "-"],
        stdout=subprocess.PIPE,
        stderr=subprocess.DEVNULL,
    )
    assert proc.stdout is not None
    lc_means: list[float] = []
    mb_means: list[np.ndarray] = []
    try:
        while True:
            raw = proc.stdout.read(fb)
            if len(raw) < fb:
                break
            img = np.frombuffer(raw, dtype=np.uint8).reshape(h, w, 3)
            luma = img[500:710, 200:1080].astype(np.float32) @ LUMA
            lc = luma[80:210, 280:600]
            lc_means.append(float(lc.mean()))
            mh, mw = luma.shape[0] // 4, luma.shape[1] // 8
            blocks = luma[: mh * 4, : mw * 8].reshape(4, mh, 8, mw).mean(axis=(1, 3))
            mb_means.append(blocks.ravel())
    finally:
        proc.stdout.close()
        proc.wait()

    print(f"{label} 0..49: {summarize_surface(lc_means, mb_means, 50)}")
    if len(lc_means) > 50:
        print(f"{label} all:   {summarize_surface(lc_means, mb_means, len(lc_means))}")


def analyze_rail(path: str, label: str) -> None:
    w, h = probe_wh(path)
    fb = w * h * 3
    proc = subprocess.Popen(
        ["ffmpeg", "-v", "error", "-i", path, "-f", "rawvideo", "-pix_fmt", "rgb24", "-"],
        stdout=subprocess.PIPE,
        stderr=subprocess.DEVNULL,
    )
    assert proc.stdout is not None
    prev = None
    d1_50: list[np.ndarray] = []
    d1_all: list[np.ndarray] = []
    max_val_50 = 0.0
    max_val_all = 0.0
    max_d1_50 = 0.0
    max_d1_all = 0.0
    idx = 0
    try:
        while True:
            raw = proc.stdout.read(fb)
            if len(raw) < fb:
                break
            img = np.frombuffer(raw, dtype=np.uint8).reshape(h, w, 3)
            roi = img[385:412, 750:940].astype(np.float32) @ LUMA
            rmax = float(roi.max())
            max_val_all = max(max_val_all, rmax)
            if idx < 50:
                max_val_50 = max(max_val_50, rmax)
            if prev is not None:
                d1 = np.abs(roi - prev)
                dmax = float(d1.max())
                max_d1_all = max(max_d1_all, dmax)
                d1_all.append(d1.ravel())
                if idx < 50:
                    max_d1_50 = max(max_d1_50, dmax)
                    d1_50.append(d1.ravel())
            prev = roi
            idx += 1
    finally:
        proc.stdout.close()
        proc.wait()

    a50 = np.concatenate(d1_50)
    print(
        f"{label} 0..49 ({min(idx, 50)}f): max_d1={max_d1_50:.2f} "
        f"p995_d1={np.percentile(a50, 99.5):.2f} max_val={max_val_50:.2f}"
    )
    if idx > 50:
        aall = np.concatenate(d1_all)
        print(
            f"{label} all   ({idx}f): max_d1={max_d1_all:.2f} "
            f"p995_d1={np.percentile(aall, 99.5):.2f} max_val={max_val_all:.2f}"
        )


def grab_crops(path: str, frames: list[int], y0: int, y1: int, x0: int, x1: int) -> dict[int, np.ndarray]:
    w, h = probe_wh(path)
    fb = w * h * 3
    last_frame = max(frames)
    frame_set = set(frames)
    proc = subprocess.Popen(
        ["ffmpeg", "-v", "error", "-i", path, "-f", "rawvideo", "-pix_fmt", "rgb24", "-"],
        stdout=subprocess.PIPE,
        stderr=subprocess.DEVNULL,
    )
    assert proc.stdout is not None
    got: dict[int, np.ndarray] = {}
    try:
        for i in range(last_frame + 1):
            raw = proc.stdout.read(fb)
            if len(raw) < fb:
                break
            if i in frame_set:
                img = np.frombuffer(raw, dtype=np.uint8).reshape(h, w, 3)
                crop = img[y0:y1, x0:x1]
                got[i] = np.repeat(np.repeat(crop, 2, axis=0), 2, axis=1)
    finally:
        proc.stdout.close()
        proc.wait()
    return got


def make_strip(main_p: str, branch_p: str, frames: list[int], y0: int, y1: int, x0: int, x1: int, out_p: str) -> None:
    m = grab_crops(main_p, frames, y0, y1, x0, x1)
    b = grab_crops(branch_p, frames, y0, y1, x0, x1)
    col_gap = np.full((m[frames[0]].shape[0], 4, 3), 32, dtype=np.uint8)
    row_m_parts = []
    row_b_parts = []
    for i, f in enumerate(frames):
        if i > 0:
            row_m_parts.append(col_gap)
            row_b_parts.append(col_gap)
        row_m_parts.append(m[f])
        row_b_parts.append(b[f])
    row_m = np.concatenate(row_m_parts, axis=1)
    row_b = np.concatenate(row_b_parts, axis=1)
    row_gap = np.full((8, row_m.shape[1], 3), 200, dtype=np.uint8)
    Image.fromarray(np.concatenate([row_m, row_gap, row_b], axis=0)).save(out_p)
    print(f"saved strip {out_p} ({row_m.shape[1]}x{row_m.shape[0] * 2 + 8})")


def main() -> None:
    cmd = sys.argv[1]
    if cmd == "surface":
        analyze_surface(sys.argv[2], sys.argv[3])
    elif cmd == "rail":
        analyze_rail(sys.argv[2], sys.argv[3])
    elif cmd == "strip":
        frames = [int(x) for x in sys.argv[4].split(",")]
        y0, y1, x0, x1 = map(int, sys.argv[5:9])
        make_strip(sys.argv[2], sys.argv[3], frames, y0, y1, x0, x1, sys.argv[9])
    else:
        sys.exit(2)


if __name__ == "__main__":
    main()
