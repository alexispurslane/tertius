#!/usr/bin/env bash
# video.sh <main dir> <fix dir> <roughness255> <out.mp4>: main left, fix right, 60 frames per second (game speed), 2x.
set -eu
main=$1; fix=$2; r=$3; out=$4
tmp=$(mktemp -d)
python3 - "$main/r$r" "$fix/r$r" "$tmp" <<'EOF'
import sys, glob, os, numpy as np
from PIL import Image
H, W = 360, 640
a, b, t = sys.argv[1:4]
def show(p):
    x = np.nan_to_num(np.fromfile(p, dtype=np.float32).reshape(H, W, 4))[..., :3]
    d = x / (1 + x)
    d = np.where(d <= 0.0031308, 12.92 * d, 1.055 * np.power(np.clip(d, 0, 1), 1 / 2.4) - 0.055)
    return (np.clip(d, 0, 1) * 255 + 0.5).astype(np.uint8)
for p in sorted(glob.glob(f'{a}/f*.raw')):
    n = os.path.basename(p)
    frame = np.concatenate([show(p), np.zeros((H, 4, 3), np.uint8), show(f'{b}/{n}')], 1)
    Image.fromarray(np.kron(frame, np.ones((2, 2, 1), np.uint8))).save(f'{t}/{n[:-4]}.png')
EOF
ffmpeg -y -loglevel error -framerate 60 -pattern_type glob -i "$tmp/f*.png" -c:v libx264 -pix_fmt yuv420p -crf 16 "$out"
rm -rf "$tmp"
