#!/usr/bin/env bash
# Tool code of #73: the timing job's wrapper (ab73b.sh) on the Mac, end to end and shortened, with the worker's layout:
# each tree is an export of the commit that the job names (git archive), the hook tree is research/issue-73-dump, the
# archive already lies in x/, and nothing is exported by hand. One round of the short deck, with no dense runs (the deck-only job).
set -euo pipefail
W=/Users/alexispurslane/.t3/worktrees/tertius/t3-20d1e141-6091edeaaf0d45d2/captures/issue73
rm -rf $W/mac8; mkdir -p $W/mac8/work/x
cd $W/mac8/work
for t in hook:research/issue-73-dump main:366e3e4c6 head:630a09161; do
    mkdir ${t%%:*}; git -C $W/../.. archive ${t#*:} | tar -x -C ${t%%:*}
done
ln -s $W/xfer/blue-danube.tgz x/blue-danube.tgz
unset TERTIUS_CONTENT_ROOT
s=$(date +%s)
AB73_RECEIVED=1 AB73_DECK=$PWD/hook/tools/research73/deck-short.json \
    bash hook/tools/research73/ab73b.sh none 1 none main head
echo "ran in $(($(date +%s) - s)) s"
find out -name gpu-timings.json | sort
cat out/stamps.txt
