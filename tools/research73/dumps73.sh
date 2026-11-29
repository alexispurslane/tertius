#!/usr/bin/env bash
# RESEARCH tool code of #73, never for merge: the dump job of fork 1's stand-off replay on a GPU worker, run in the
# job's work folder, where this tree is the folder `hook`.
#   bash hook/tools/research73/dumps73.sh <transfer code>
# 1. job.sh receives the cooked models, checks the shuttle, builds the research hook and dumps the corridor walk at
#    the worker's ticks 1256 and 1257 (the Mac's walk frames 126 and 127). The replay reads tick 1257, so the job
#    drops tick 1256's pack to keep the return small.
# 2. dump73-deck.sh dumps the timing deck at tick 400, and reduce.py packs it.
# Every face's light then exists at variants 1 to 4 (the axis place, one word) and 5, 6, 7 and 9 (the 3D surface
# place, three words), at stand-offs of 0, 0.05, 0.1 and 0.2 cell, beside the yardstick (variant 8).
set -euo pipefail
work=$PWD
out=$work/out
tools=$work/hook/tools/research73
bash "$tools/job.sh" "$1"
rm -f "$out/frame-1256.npz" "$out/p01256.json" "$out/f1256.jpg"
# job.sh sets the content root for its own runs only; the deck's dump needs it too.
export TERTIUS_CONTENT_ROOT=$work/content
bash "$tools/dump73-deck.sh" "$work/hook" "$work/deck" || { tail -30 "$work/deck.log" >&2; exit 8; }
python3 -I "$tools/reduce.py" "$work/deck/v-1" "$out/deck-0400.npz"
cp "$work/deck/run/p00400.json" "$out/"
python3 -I -c "
import sys
from PIL import Image
Image.open(sys.argv[1]).convert('RGB').save(sys.argv[2], quality=88)
" "$work/deck/run/d0400.png" "$out/d0400.jpg"
echo "STAMP deck $(date +%s)" >> "$out/stamps.txt"
