#!/usr/bin/env bash
# pictures.sh: the labeled sheets of #268's path-trace comparison (run in the dev shell from pt268/).
set -e
for r in 26 51; do
  if [ $r = 26 ]; then k=0.5328; R=r10; else k=0.5331; R=r20; fi
  set -- "main 512e4158a, walk frame 100"=d/main/r$r/walk.raw "fix 778ec6f26, walk frame 100"=d/fix/r$r/walk.raw \
    "ray mean on the floor (fix, 252 still frames)"="floor:d/fix/r$r/raymean.raw|d/fix/r$r/still.raw" "path trace, 16384 rays per pixel"=trace/pt-r$r.raw
  python3 sheet.py pictures/$R.png $k - 1 "$@"
  python3 sheet.py pictures/crop-$R.png $k 150,165,480,320 3 "$@"
  extra=(); [ $r = 51 ] && extra=("hand-over off (rays only), walk"=d/handover0/r$r/walk.raw)
  python3 sheet.py pictures/switches-$R.png $k 150,165,480,320 2 "fix walk"=d/fix/r$r/walk.raw "spread box taps off, walk"=d/taps0/r$r/walk.raw \
    "noise history off, walk"=d/noise0/r$r/walk.raw "temporal accumulation off, walk"=d/temporal0/r$r/walk.raw "${extra[@]}" \
    "ray mean (4 block rays + own ray)"="floor:d/fix/r$r/raymean.raw|d/fix/r$r/still.raw" \
    "ray mean, one ray per pixel"="floor:d/oneray/r$r/raymean.raw|d/fix/r$r/still.raw" "path trace"=trace/pt-r$r.raw
done
