#!/usr/bin/env bash
# RESEARCH tool code of #73, never for merge: the takes of stills73.sh, the one command line of the job and of its check
# on the Mac. The trees are folders in <work> with a Release build, main first.
#   bash takes73.sh <work> <out> <video tree> <tree>...
# TAKES73_SCRIPTS names another folder of the four scripts (still-corridor, still-cockpit, still-deck and walk.json),
# such as the Mac check's short copies; by default they are this folder's. TERTIUS_CONTENT_ROOT names the content.
# TAKES73_SCENES names the still scenes (default: corridor cockpit deck; empty for the walk alone), and
# TAKES73_WALK_STOPS the walk's exposure when the corridor's still is not taken.
set -euo pipefail
work=$1 out=$2 video=$3
shift 3
trees=("$@")
tools=$(cd "$(dirname "$0")" && pwd)
scripts=${TAKES73_SCRIPTS:-$tools}
stamp() { echo "STAMP $1 $(date +%s)" | tee -a "$out/stamps.txt"; }
# render <tree> <script> <run folder> [--exposure <stops>]
render() {
    local tree=$1 script=$2 dir=$3
    shift 3
    (cd "$work/$tree" && src/Tertius.Demo/bin/Release/net11.0/Tertius.Demo --script "$script" --headless --out "$dir" "$@") \
        > "$dir.log" 2>&1 || { tail -20 "$dir.log" >&2; exit 6; }
}
jpeg() { python3 -I -c "
import sys
from PIL import Image
Image.open(sys.argv[1]).convert('RGB').save(sys.argv[2], quality=92)
" "$1" "$2"; }
settled() { python3 -I -c "import json, sys; print(json.load(open(sys.argv[1]))[-1]['stops'])" "$1/exposure.json"; }
for scene in ${TAKES73_SCENES-corridor cockpit deck}; do
    script=$scripts/still-$scene.json
    mkdir -p "$work/s"
    render "${trees[0]}" "$script" "$work/s/$scene-settle"
    stops=$(settled "$work/s/$scene-settle")
    echo "$scene $stops" >> "$out/exposures.txt"
    regions=grid
    [ "$scene" = corridor ] && regions=corridor
    for tree in "${trees[@]}"; do
        render "$tree" "$script" "$work/s/$scene-$tree" --exposure "$stops"
        cp "$work/s/$scene-$tree/still-000059.png" "$work/s/$scene-$tree.png"
        jpeg "$work/s/$scene-$tree.png" "$out/$scene-$tree.jpg"
    done
    python3 -I "$tools/means73.py" "$regions" "$out/means-$scene.json" "$work"/s/"$scene"-*.png
    python3 -I -c "
import json, sys
d = json.load(open(sys.argv[1]))
pose = [e for e in d['entities'] if e['id'] == d['camera']][0]['pose']
json.dump({'tick': d['tick'], 'camera': d['camera'], 'pose': pose}, open(sys.argv[2], 'w'))
" "$work/s/$scene-${trees[0]}/p-still.json" "$out/camera-$scene.json"
    stamp "$scene"
done
stops=${TAKES73_WALK_STOPS:-$(grep corridor "$out/exposures.txt" | cut -d' ' -f2)}
for tree in "${trees[0]}" "$video"; do
    render "$tree" "$scripts/walk.json" "$work/walk-$tree" --exposure "$stops"
    python3 -I "$tools/means73.py" corridor "$out/walk-means-$tree.json" "$work/walk-$tree"/cockpit-*.png
    stamp "walk-$tree"
done
ffmpeg -loglevel error -framerate 30 -i "$work/walk-${trees[0]}/cockpit-%06d.png" -framerate 30 \
    -i "$work/walk-$video/cockpit-%06d.png" -filter_complex '[0][1]hstack,scale=1920:-2' -c:v libx264 -crf 24 \
    -pix_fmt yuv420p -y "$out/walk-${trees[0]}-vs-$video.mp4"
