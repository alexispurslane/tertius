# vid.sh <left dir> <right dir> <r255> <out.mp4>: the plain walk video, left and right side by side, frames 0..119 at
# 60 fps, native exposure 0.5331, Reinhard per channel and gamma 2.2, no labels (as 281D/scripts/vid.sh).
set -e
L=$1; R=$2; r=$3; out=$4; T=$(mktemp -d /tmp/claude-1000/-home-alexis--t3-worktrees-tertius-t3-79bae27f-e9dde9ea07f5a464/5369ec58-fe9a-43ba-b4b7-9915865e9603/scratchpad/281D2/vpng.XXXX)
python3 - "$L" "$R" "$r" "$T" <<'PY'
import numpy as np, os, sys
L, R, r, T = sys.argv[1:5]; w, h = 640, 360; k = 0.5331
for side, src in (('l', L), ('r', R)):
    os.makedirs(f'{T}/{side}', exist_ok=True)
    for i in range(120):
        a = np.nan_to_num(np.fromfile(f'{src}/r{r}/f{i:03d}.raw', dtype=np.float32).reshape(h, w, 4)[:, :, :3]) * k
        y = np.clip(a / (1 + a), 0, 1) ** (1 / 2.2)
        with open(f'{T}/{side}/{i:03d}.ppm', 'wb') as f:
            f.write(f'P6 {w} {h} 255\n'.encode()); f.write((y * 255 + 0.5).astype(np.uint8).tobytes())
PY
ffmpeg -nostdin -y -loglevel error -framerate 60 -i $T/l/%03d.ppm -framerate 60 -i $T/r/%03d.ppm -filter_complex "[0][1]hstack=inputs=2" -c:v libx264 -crf 14 -pix_fmt yuv420p $out
rm -rf $T; ls -la $out
