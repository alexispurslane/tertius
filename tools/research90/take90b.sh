#!/usr/bin/env bash
# RESEARCH tool code of #90, never for merge: the second take of the diagnosis, like take90a.sh (the same tree, walk,
# exposure and every face of the environment map redrawn in each frame), with the script's own switches:
#   offenv   the light volume off and the environment map off (--environment-map off): the screen's direct light, the
#            screen trace and the hemisphere of World.Ambient. Against `off`, it shows whether the environment map's
#            light is what steps in the volume-off walk.
#   offdump  the volume-off walk with the HDR, distance and normal targets dumped at shown frames 85 to 140 (walk
#            frames 83 to 138) into <out>/dumps-off: with the volume off the direct light is the same as in the base
#            walk, so the HDR difference at fixed wall points holds only the environment map's terms and the volume's.
#   snap2    the base walk with the 1 m grid's snap moved by 0.2 of a cell (TERTIUS_DEBUG_VOLUME_SNAP "0;0;0.2"):
#            the grid snaps along z 0.2 m (4 frames) later, so a step of its snap moves with it.
#   lagdump, lagoffdump  the walk with the environment map's usual lag (TERTIUS_DEBUG_EVERY_FACE=0), volume on and
#            off, with the targets dumped at shown frames 130 to 140 (picture frames 129 to 139) into <out>/dumps-lag
#            and <out>/dumps-lagoff. Against the settled dumps (every face redrawn), only the map's terms differ.
#   caplog   the base walk with the capture's log (TERTIUS_DEBUG_CAPTURE_LOG, #93): per frame, each instance's camera
#            distance, radius, the grids it is drawn into and the grid after which the capture's stop ends it.
#   nostop   the same with the capture's stop for coarser grids turned off (TERTIUS_DEBUG_CAPTURE_NO_STOP=1, #93).
#   noperson the base walk with the walking person (meshes 178, 179 and 180) left out of the volume's capture
#            (TERTIUS_DEBUG_CAPTURE_SKIP_MESHES, #93), dumped at shown frames 130 to 140 into <out>/dumps-noperson.
#   a1noperson, a1  #93's form A1 (a tree built with it): the walk with the person (meshes 178 to 181) left
#            out of the capture, and with the person in, dumped at shown frames 126 to 140 (picture frames 125
#            to 139) into <out>/dumps-a1noperson and <out>/dumps-a1. a1 also writes the capture's log to <out>/capture-a1.log.
#   nobloom  the base walk with the bloom off (--bloom off): against `base`, it shows whether the canopy's change at
#            frame 101 is the glare of the lamp that leaves the view.
# EXPOSURE (stops) replaces the held exposure, and the walk's folder then ends in -<EXPOSURE>: without the map the
# ambient light is the outdoor hemisphere, which is white at the corridor's 2.2586665 stops.
# usage: [EXPOSURE=s] take90b.sh <tree> <out> [walks...]   (default: offenv nobloom)
set -euo pipefail
tree=$1
out=$2
shift 2
walks=("$@")
[ ${#walks[@]} -gt 0 ] || walks=(offenv nobloom)
here=$(cd "$(dirname "$0")" && pwd)
export TERTIUS_CONTENT_ROOT=/Users/alexispurslane/Development/tertius/content
shuttle=$(shasum -a 256 "$TERTIUS_CONTENT_ROOT/tertius.demo/bin/assets/blue-danube/lunar-shuttle/lunarshuttle.model/model.glb" | cut -c1-64)
echo "shuttle sha256: $shuttle"
[ "$shuttle" = 5fa69fb0be669664d2f0986700c027d176c7bde524ae643df9d3c2a7122331d5 ] || { echo "not the fixed shuttle" >&2; exit 3; }
mkdir -p "$out"
walk() {
    local name=$1 flags=$2
    shift 2
    local dir=$out/$name${EXPOSURE:+-$EXPOSURE}
    rm -rf "$dir"
    mkdir -p "$dir"
    local s=$(date +%s)
    # $flags splits into the script's switches on purpose.
    (cd "$tree" && env TERTIUS_DEBUG_EVERY_FACE=1 "$@" src/Tertius.Demo/bin/Release/net11.0/Tertius.Demo \
        --script "$here/walk.json" --headless --out "$dir" --exposure ${EXPOSURE:-2.2586665} $flags) > "$dir.log" 2>&1 \
        || { tail -20 "$dir.log" >&2; exit 6; }
    echo "$name: $(ls "$dir"/cockpit-*.png | wc -l) frames in $(($(date +%s) - s)) s"
}
for w in "${walks[@]}"; do
    case $w in
        offenv) walk offenv "--environment-map off" TERTIUS_LIGHT_VOLUME=0 ;;
        offdump)
            mkdir -p "$out/dumps-off"
            walk offdump "" TERTIUS_LIGHT_VOLUME=0 TERTIUS_DEBUG_VOLUME_FRAMES=85-140 TERTIUS_DEBUG_VOLUME_DUMP="$out/dumps-off/volume"
            ;;
        snap2) walk snap2 "" TERTIUS_DEBUG_VOLUME_SNAP="0;0;0.2" ;;
        lagdump)
            mkdir -p "$out/dumps-lag"
            walk lagdump "" TERTIUS_DEBUG_EVERY_FACE=0 TERTIUS_DEBUG_VOLUME_FRAMES=130-140 TERTIUS_DEBUG_VOLUME_DUMP="$out/dumps-lag/volume"
            ;;
        lagoffdump)
            mkdir -p "$out/dumps-lagoff"
            walk lagoffdump "" TERTIUS_LIGHT_VOLUME=0 TERTIUS_DEBUG_EVERY_FACE=0 TERTIUS_DEBUG_VOLUME_FRAMES=130-140 TERTIUS_DEBUG_VOLUME_DUMP="$out/dumps-lagoff/volume"
            ;;
        caplog) rm -f "$out/capture.log"; walk caplog "" TERTIUS_DEBUG_CAPTURE_LOG="$out/capture.log" ;;
        nostop) rm -f "$out/capture-nostop.log"; walk nostop "" TERTIUS_DEBUG_CAPTURE_NO_STOP=1 TERTIUS_DEBUG_CAPTURE_LOG="$out/capture-nostop.log" ;;
        noperson)
            mkdir -p "$out/dumps-noperson"
            walk noperson "" TERTIUS_DEBUG_CAPTURE_SKIP_MESHES=178,179,180 TERTIUS_DEBUG_VOLUME_FRAMES=130-140 TERTIUS_DEBUG_VOLUME_DUMP="$out/dumps-noperson/volume"
            ;;
        a1noperson)
            mkdir -p "$out/dumps-a1noperson"
            walk a1noperson "" TERTIUS_DEBUG_CAPTURE_SKIP_MESHES=178,179,180,181 TERTIUS_DEBUG_VOLUME_FRAMES=126-140 TERTIUS_DEBUG_VOLUME_DUMP="$out/dumps-a1noperson/volume"
            ;;
        a1)
            mkdir -p "$out/dumps-a1"; rm -f "$out/capture-a1.log"
            walk a1 "" TERTIUS_DEBUG_CAPTURE_LOG="$out/capture-a1.log" TERTIUS_DEBUG_VOLUME_FRAMES=126-140 TERTIUS_DEBUG_VOLUME_DUMP="$out/dumps-a1/volume"
            ;;
        nobloom) walk nobloom "--bloom off" TERTIUS_DEBUG_NONE=0 ;;
        *) echo "unknown walk $w" >&2; exit 2 ;;
    esac
done
