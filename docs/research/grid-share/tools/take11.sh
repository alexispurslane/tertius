#!/usr/bin/env bash
# Tool code of #75: e18's corridor walk with the 0.5 m grid's snap place moved by 0.025 and by 0.1 of a cell, beside the
# 0.05 of take 7: the missing tail of the share's ramp adds an error in proportion to the move, and a dependence on the
# placement would not. Inside the dev shell and under the GPU lock.
set -euo pipefail
W=/Users/alexispurslane/.t3/worktrees/tertius/t3-20d1e141-6091edeaaf0d45d2/captures/issue73/stop75
export TERTIUS_CONTENT_ROOT=/Users/alexispurslane/Development/tertius/content
S=$W/../r73/tools/research73/walk.json
for d in 0.025 0.1; do
    out=$W/walk-e18/s1-$d; rm -rf $out; s=$(date +%s)
    (cd $W/e18 && env TERTIUS_DEBUG_EVERY_FACE=1 TERTIUS_DEBUG_VOLUME_SNAP="0;$d" src/Tertius.Demo/bin/Release/net11.0/Tertius.Demo \
        --script $S --headless --out $out --exposure 2.2586665 > $out.log 2>&1)
    echo "$out: $(ls $out/cockpit-*.png | wc -l) frames in $(($(date +%s) - s)) s"
done
