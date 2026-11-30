#!/usr/bin/env bash
# Tool code of #75: the Mac A/B of the sweep's cost repair, inside the dev shell and under the GPU lock.
# 1. The timing job's wrapper (ab73b.sh of #73) on the Mac with the worker's layout, 4 rounds of the full timing deck:
#    main 4ed3fea43, e18 (research/issue-75-e18) and e18r (research/issue-75-e18r, the repair).
# 2. e18r's corridor and deck stills at main's exposures, against e18's: the repair must leave the picture alone.
set -euo pipefail
W=/Users/alexispurslane/.t3/worktrees/tertius/t3-20d1e141-6091edeaaf0d45d2/captures/issue73
rm -rf $W/mac75r; mkdir -p $W/mac75r/work/x
cd $W/mac75r/work
for t in hook:research/issue-73-dump main:4ed3fea43 e18:research/issue-75-e18 e18r:research/issue-75-e18r; do
    mkdir ${t%%:*}; git -C $W/../.. archive ${t#*:} | tar -x -C ${t%%:*}
done
ln -s $W/xfer/blue-danube.tgz x/blue-danube.tgz
( unset TERTIUS_CONTENT_ROOT; AB73_RECEIVED=1 bash hook/tools/research73/ab73b.sh none 4 none main e18 e18r )
export TERTIUS_CONTENT_ROOT=/Users/alexispurslane/Development/tertius/content
for scene in corridor deck; do
    stops=$(awk -v s=$scene '$1 == s {print $2}' $W/stop75/stills/exposures.txt)
    out=$W/stop75/stills/$scene-e18r
    (cd $W/stop75/e18r && src/Tertius.Demo/bin/Release/net11.0/Tertius.Demo --script $W/stop75/scripts/still-$scene.json \
        --headless --out $out --exposure "$stops" > $out.log 2>&1)
    cp $out/still-000059.png $W/stop75/stills/$scene-e18r.png
    echo "$scene e18r done"
done
