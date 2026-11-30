#!/usr/bin/env bash
# Tool code of #73: the corridor walk on the Mac of main 366e3e4c6 and of the head 7e72d6265 (main 366e3e4c6 merged), for #76's plain video.
set -euo pipefail
W=/Users/alexispurslane/.t3/worktrees/tertius/t3-20d1e141-6091edeaaf0d45d2/captures/issue73
export TERTIUS_CONTENT_ROOT=/Users/alexispurslane/Development/tertius/content
for t in main-366 head-7e7; do
    rm -rf $W/macwalk/$t
    s=$(date +%s)
    (cd $W/$t && src/Tertius.Demo/bin/Release/net11.0/Tertius.Demo --script $W/hook-tree/tools/research73/walk.json --headless \
        --out $W/macwalk/$t --exposure 2.2586665 > $W/macwalk/$t.log 2>&1)
    echo "$t: $(ls $W/macwalk/$t/cockpit-*.png | wc -l) frames in $(($(date +%s) - s)) s"
done
