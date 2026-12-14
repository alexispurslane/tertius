#!/usr/bin/env bash
# crops.sh <work folder> <variant> <seed> <frames after the turn...>: for each frame, the crop x 700-1280, y 300-680 of
# the turn's film <work folder>/films/<variant>-turn-s<seed>.mkv and of its control, and 8 times their difference around
# gray, into <work folder>/pics. Run it inside the dev shell.
set -eu
work=$1; v=$2; s=$3; shift 3
mkdir -p "$work/pics"
for k in "$@"; do
  n=$((1140 + k))
  for kind in turn control; do
    ffmpeg -v error -y -i "$work/films/$v-$kind-s$s.mkv" -vf "select='eq(n,$n)',crop=580:380:700:300" \
      -fps_mode passthrough -frames:v 1 "$work/pics/$v-$kind-s$s-f$k.png"
  done
  ffmpeg -v error -y -i "$work/pics/$v-turn-s$s-f$k.png" -i "$work/pics/$v-control-s$s-f$k.png" -filter_complex \
    "[0:v]format=gbrp[a];[1:v]format=gbrp[b];[a][b]blend=all_expr='128+8*(A-B)'" "$work/pics/$v-diff8-s$s-f$k.png"
done
