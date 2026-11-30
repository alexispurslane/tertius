#!/usr/bin/env bash
# Tool code of #75: the pictures of the pull request and the user's video, after the merge of main 22fc1729c. Two trees,
# each its own Release build: main = ../main-22f (an export of main 22fc1729c) and head = head75 (an export of the
# branch's head). The shuttle must be the fixed one. 1. The settled stills of the four scenes: main renders each scene
# with the exposure that follows the view, its last capture's stops are the settled exposure, and both trees hold it;
# the 60th capture is the still. 2. The corridor walk of #73 at the exposure of the earlier walks, for the video.
# Inside the dev shell and under the GPU lock.
set -euo pipefail
W=/Users/alexispurslane/.t3/worktrees/tertius/t3-20d1e141-6091edeaaf0d45d2/captures/issue73/stop75
export TERTIUS_CONTENT_ROOT=/Users/alexispurslane/Development/tertius/content
shuttle=$(shasum -a 256 "$TERTIUS_CONTENT_ROOT/tertius.demo/bin/assets/blue-danube/lunar-shuttle/lunarshuttle.model/model.glb" | cut -c1-64)
echo "shuttle sha256: $shuttle"
[ "$shuttle" = 5fa69fb0be669664d2f0986700c027d176c7bde524ae643df9d3c2a7122331d5 ] || { echo "not the fixed shuttle" >&2; exit 3; }
out=$W/final
rm -rf "$out"; mkdir -p "$out"
dir_of() { [ "$1" = main ] && echo "$W/../main-22f" || echo "$W/head75"; }
render() {
    local t=$1 script=$2 dir=$3
    shift 3
    (cd "$(dir_of "$t")" && src/Tertius.Demo/bin/Release/net11.0/Tertius.Demo --script "$script" --headless --out "$dir" "$@") \
        > "$dir.log" 2>&1 || { tail -20 "$dir.log" >&2; exit 6; }
}
for scene in corridor cockpit deck hallway; do
    render main "$W/scripts/still-$scene.json" "$out/$scene-settle"
    stops=$(python3 -I -c "import json, sys; print(json.load(open(sys.argv[1]))[-1]['stops'])" "$out/$scene-settle/exposure.json")
    echo "$scene $stops" >> "$out/exposures.txt"
    for t in main head; do
        render $t "$W/scripts/still-$scene.json" "$out/$scene-$t" --exposure "$stops"
        cp "$out/$scene-$t/still-000059.png" "$out/$scene-$t.png"
    done
    echo "$scene done at $stops stops"
done
for t in main head; do
    s=$(date +%s)
    render $t "$W/../r73/tools/research73/walk.json" "$out/walk-$t" --exposure 2.2586665
    echo "walk $t: $(ls "$out/walk-$t"/cockpit-*.png | wc -l) frames in $(($(date +%s) - s)) s"
done
