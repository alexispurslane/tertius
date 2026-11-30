#!/usr/bin/env bash
# Tool code of #73 and #67: part 2 of the patch hunt on the Mac, with the research hook of shift-hook.py in an export of
# the head c4fc0bfb1 (shift-head) and of main c0b1d63bf (shift-main).
# 1. The hook's proof: #67's snap scene (ResearchSnapOffsetProof) in each tree without an offset and with the 0.5 m grid
#    moved by +1 and by -1 cell along x. One of the two offsets at x 0.24 m must give the wall's red at x 0.26 m.
# 2. The corridor walk (walk.json) as PNG frames, at the exposure of part 1:
#    head: base; no lag (TERTIUS_DEBUG_EVERY_FACE=1); volume off with no lag; each grid moved by one cell along z.
#    main: base; each grid moved by one cell along z.
set -euo pipefail
W=/Users/alexispurslane/.t3/worktrees/tertius/t3-20d1e141-6091edeaaf0d45d2/captures/issue73
S=$W/hook-tree/tools/research73/walk.json
O=$W/part2
rm -rf $O; mkdir -p $O
export TERTIUS_CONTENT_ROOT=/Users/alexispurslane/Development/tertius/content
for tree in main head; do
    for shift in "" "0,0,0;1,0,0" "0,0,0;-1,0,0"; do
        (cd $W/shift-$tree && TERTIUS_RESEARCH_OUT=$O/proof-$tree.txt TERTIUS_DEBUG_VOLUME_SHIFT="$shift" \
            dotnet test --project tests/Tertius.Rendering.Tests -c Checked --no-build --filter-method '*ResearchSnapOffsetProof' \
            > $O/proof-$tree.log 2>&1) || { tail -20 $O/proof-$tree.log; exit 1; }
    done
    cat $O/proof-$tree.txt
done
walk() { local tree=$1 name=$2; shift 2
    s=$(date +%s)
    (cd $W/shift-$tree && env "$@" src/Tertius.Demo/bin/Release/net11.0/Tertius.Demo --script $S --headless --out $O/$name \
        --exposure 2.2586665 > $O/$name.log 2>&1)
    echo "$name: $(ls $O/$name/cockpit-*.png | wc -l) frames in $(($(date +%s) - s)) s"
}
walk head head-base X=1
walk head head-nolag TERTIUS_DEBUG_EVERY_FACE=1
walk head off-nolag TERTIUS_DEBUG_EVERY_FACE=1 TERTIUS_LIGHT_VOLUME=0
walk head head-g0 TERTIUS_DEBUG_VOLUME_SHIFT="0,0,1"
walk head head-g1 TERTIUS_DEBUG_VOLUME_SHIFT="0,0,0;0,0,1"
walk head head-g2 TERTIUS_DEBUG_VOLUME_SHIFT="0,0,0;0,0,0;0,0,1"
walk main main-base X=1
walk main main-g0 TERTIUS_DEBUG_VOLUME_SHIFT="0,0,1"
walk main main-g1 TERTIUS_DEBUG_VOLUME_SHIFT="0,0,0;0,0,1"
walk main main-g2 TERTIUS_DEBUG_VOLUME_SHIFT="0,0,0;0,0,0;0,0,1"
