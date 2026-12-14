#!/usr/bin/env bash
# Publishes main, the branch and the forced-rebase tree under nice, waits for a load under 6, then runs the interleaved
# A/B takes with the GPU lock alone: demo-surface with all three trees, then the deck with main and the branch.
W=/home/alexis/.t3/worktrees/tertius/issue-374
M=/home/alexis/.t3/worktrees/tertius/ab-374-main
F=/home/alexis/.t3/worktrees/tertius/ab-374-force
S=/tmp/claude-1000/-home-alexis--t3-worktrees-tertius-t3-b487272c-54fa5c703e905725/b5e1aa6e-f642-4517-8616-165c694fa4b1/scratchpad
Q=$(( $(nproc) / 4 ))
for t in $M $W $F; do
  (cd $t && DOTNET_PROCESSOR_COUNT=$Q nice -n 10 bash tools/demo-publish.sh $S/pub374-$(basename $t).log) || { echo "publish $t failed"; exit 1; }
done
echo published
until awk '{ exit !($1 < 6) }' /proc/loadavg; do sleep 60; done
echo "load $(cut -d' ' -f1-3 /proc/loadavg)"
export DEMO_ARGS='--size 1920x1080 --video none --step-timestamps on' AB_SKIP_BUILD=1
cd $W
cp docs/research/issue-97/scripts/time-surface.json docs/research/issue-97/scripts/time-deck.json $S/
rm -rf $S/ab374-surface $S/ab374-deck
bash tools/ab-timing/ab_run.sh $S/ab374-surface $S/time-surface.json 5 main=$M branch=$W force=$F; echo "surface rc $?"
until awk '{ exit !($1 < 6) }' /proc/loadavg; do sleep 60; done
bash tools/ab-timing/ab_run.sh $S/ab374-deck $S/time-deck.json 5 main=$M branch=$W; echo "deck rc $?"
