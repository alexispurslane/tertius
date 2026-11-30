#!/usr/bin/env bash
# RESEARCH tool code of #90, never for merge: the first take of the diagnosis on the Mac, inside the dev shell and under
# the GPU lock. The tree is an export of research/issue-90-dump (main 77e7203f6 and the research hooks) with a Release
# build. Every walk is the corridor walk of #73 (walk.json, 180 frames at one tick each, frame k at tick 1132 + k) at the held exposure 2.2586665,
# with every face of the environment map redrawn in each frame (TERTIUS_DEBUG_EVERY_FACE=1), so the map's lag is out.
#   base     the walk, with the frame log (cascades, lights, shadow slots)
#   off      the walk with the light volume off: the control of the volume's part of the picture
#   shift0   the 0.25 m grid placed one whole cell away along z
#   shift2   the 1 m grid placed one whole cell away along z
#   dump     the walk with the volume's buffer dumped at the walk's frames 84 to 139 (shown frames 85 to 140: one shown
#            frame per capture, counted from 1)
# usage: take90a.sh <tree> <out> [walks...]   (default: base off shift0 shift2 dump)
set -euo pipefail
tree=$1
out=$2
shift 2
walks=("$@")
[ ${#walks[@]} -gt 0 ] || walks=(base off shift0 shift2 dump)
here=$(cd "$(dirname "$0")" && pwd)
export TERTIUS_CONTENT_ROOT=/Users/alexispurslane/Development/tertius/content
shuttle=$(shasum -a 256 "$TERTIUS_CONTENT_ROOT/tertius.demo/bin/assets/blue-danube/lunar-shuttle/lunarshuttle.model/model.glb" | cut -c1-64)
echo "shuttle sha256: $shuttle"
[ "$shuttle" = 5fa69fb0be669664d2f0986700c027d176c7bde524ae643df9d3c2a7122331d5 ] || { echo "not the fixed shuttle" >&2; exit 3; }
mkdir -p "$out"
walk() {
    local name=$1
    shift
    local dir=$out/$name
    rm -rf "$dir"
    mkdir -p "$dir"
    local s=$(date +%s)
    (cd "$tree" && env TERTIUS_DEBUG_EVERY_FACE=1 "$@" src/Tertius.Demo/bin/Release/net11.0/Tertius.Demo \
        --script "$here/walk.json" --headless --out "$dir" --exposure 2.2586665) > "$dir.log" 2>&1 \
        || { tail -20 "$dir.log" >&2; exit 6; }
    echo "$name: $(ls "$dir"/cockpit-*.png | wc -l) frames in $(($(date +%s) - s)) s"
}
for w in "${walks[@]}"; do
    case $w in
        base) walk base TERTIUS_DEBUG_FRAME_LOG="$out/frames.log" ;;
        off) walk off TERTIUS_LIGHT_VOLUME=0 ;;
        shift0) walk shift0 TERTIUS_DEBUG_VOLUME_SHIFT="0,0,1" ;;
        shift2) walk shift2 TERTIUS_DEBUG_VOLUME_SHIFT="0,0,0;0,0,0;0,0,1" ;;
        dump)
            mkdir -p "$out/dumps"
            walk dump TERTIUS_DEBUG_VOLUME_FRAMES=85-140 TERTIUS_DEBUG_VOLUME_DUMP="$out/dumps/volume"
            ;;
        *) echo "unknown walk $w" >&2; exit 2 ;;
    esac
done
