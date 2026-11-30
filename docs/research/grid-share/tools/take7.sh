#!/usr/bin/env bash
# Tool code of #75: a take of the span variant on the Mac, inside the dev shell and under the GPU lock, for one tree
# (e18: 16, 16, 18; e20: 16, 16, 20). usage: take7.sh <tree> <walks: all|nolag>
# 1. The tests: the red test, the small-step proof (ResearchSnapContinuity75), the closure table, #25's three tests on
#    their old scenes and the opaque sheet.
# 2. The settled stills of the four scenes at main's exposures (stills/exposures.txt).
# 3. The corridor walk with no map lag, and with `all` the same walk with the place where each grid snaps moved by 0.05
#    of a cell (TERTIUS_DEBUG_VOLUME_SNAP), one grid per walk.
set -euo pipefail
W=/Users/alexispurslane/.t3/worktrees/tertius/t3-20d1e141-6091edeaaf0d45d2/captures/issue73/stop75
t=$1 walks=$2
export TERTIUS_CONTENT_ROOT=/Users/alexispurslane/Development/tertius/content
rm -f $W/tests-$t.txt
(cd $W/$t && TERTIUS_RESEARCH_OUT=$W/tests-$t.txt TERTIUS_VOLUME_REPORT=$W/tests-$t.txt \
    dotnet test --project tests/Tertius.Rendering.Tests -c Checked --no-build \
    --filter-method '*AnEndWallLitAlongACorridorChangesNoMoreAtASnap*' --filter-method '*ResearchCorridorAcrossASnap' \
    --filter-method '*ResearchSkyThroughTheOuterGridsLastRingAcrossASnap' --filter-method '*ResearchSkyClosureByWallDistance' \
    --filter-method '*WallsInTheOuterGridsShellCloseTheSky*' --filter-method '*ASunlitReflectorInTheOuterGridsShell*' \
    --filter-method '*AnOpaqueSheetInsideTheFineGrid*' > $W/tests-$t.log 2>&1) || true
grep -E "total:|failed:|succeeded:" $W/tests-$t.log | tr '\n' ' '; echo " (tests $t)"
while read -r scene stops; do
    out=$W/stills/$scene-$t
    (cd $W/$t && src/Tertius.Demo/bin/Release/net11.0/Tertius.Demo --script $W/scripts/still-$scene.json --headless \
        --out $out --exposure "$stops" > $out.log 2>&1)
    cp $out/still-000059.png $W/stills/$scene-$t.png
    echo "$scene $t done"
done < $W/stills/exposures.txt
S=$W/../r73/tools/research73/walk.json
walk() { local name=$1; shift
    local out=$W/walk-$t/$name; mkdir -p $W/walk-$t; rm -rf $out; s=$(date +%s)
    (cd $W/$t && env "$@" src/Tertius.Demo/bin/Release/net11.0/Tertius.Demo --script $S --headless --out $out \
        --exposure 2.2586665 > $out.log 2>&1)
    echo "$out: $(ls $out/cockpit-*.png | wc -l) frames in $(($(date +%s) - s)) s"
}
walk nolag TERTIUS_DEBUG_EVERY_FACE=1
if [ "$walks" = all ]; then
    walk s0 TERTIUS_DEBUG_EVERY_FACE=1 TERTIUS_DEBUG_VOLUME_SNAP="0.05"
    walk s1 TERTIUS_DEBUG_EVERY_FACE=1 TERTIUS_DEBUG_VOLUME_SNAP="0;0.05"
    walk s2 TERTIUS_DEBUG_EVERY_FACE=1 TERTIUS_DEBUG_VOLUME_SNAP="0;0;0.05"
fi
