#!/usr/bin/env bash
# Research take of #47 for #59: three stills ahead of the shuttle's nose, the nose lamps 1.5, 3.5 and 7.5 m from the
# camera, so that they lie in the 0.25 m, the 0.5 m and the 1 m grid. Both sides run with tools/camera-hook.patch and
# main's fixed shuttle (the export's content folder). Run it in the repository root, in the dev shell, under the GPU lock.
#   bash docs/research/light-volume-walls/tools/lamps-take.sh main|branch|proof-main|proof-41 [stops]
# With stops, the run uses that fixed exposure and writes into <side>-<stops>: one pair is main and the branch at main's
# settled exposure of one distance.
set -eu
root=$(pwd)
export_tree=$root/captures/issue47/main-tree
export TERTIUS_CONTENT_ROOT=$export_tree/content
cameras="bow-camera=0,-1.8,-16.0,0,-1.8,-14.5;window-camera=0,-1.6,-18.0,0,-1.8,-14.5;port-window-camera=0,-1.4,-22.0,0,-1.8,-14.5"
script=$root/docs/research/light-volume-walls/tools/lamps.json
case $1 in
main) demo=$export_tree/src/Tertius.Demo/bin/Release/net11.0/Tertius.Demo ;;
branch) demo=$root/src/Tertius.Demo/bin/Release/net11.0/Tertius.Demo ;;
proof-main) demo=$export_tree/src/Tertius.Demo/bin/Release/net11.0/Tertius.Demo; cameras= ;;
proof-41) demo=/Users/alexispurslane/.t3/worktrees/tertius/t3-1e09591f-faa01660d5fa1f22/src/Tertius.Demo/bin/Release/net11.0/Tertius.Demo; cameras= ;;
esac
out=$root/captures/issue47/lamps/$1${2:+-$2}
exposure=()
[ -n "${2:-}" ] && exposure=(--exposure "$2")
mkdir -p "$out"
case $1 in
proof-*) script=$root/docs/research/light-volume-walls/tools/proof.json ;;
branch) export TERTIUS_DEBUG_VOLUME_EVERY_CAPTURE=$out/still ;;
esac
TERTIUS_RESEARCH_CAMERAS=$cameras "$demo" --script "$script" --headless --out "$out" ${exposure[@]+"${exposure[@]}"} > "$out/render.log" 2>&1
echo "done $1"
