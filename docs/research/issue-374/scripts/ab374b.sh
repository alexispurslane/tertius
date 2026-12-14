#!/usr/bin/env bash
# Control for #374: the branch with RebuildsRebasedLevels on, so no level takes AllowUpdate. Surface: main, branch,
# noupdate. Then the deck again, main and branch, as the first deck take ran under a load of 20.
W=/home/alexis/.t3/worktrees/tertius/issue-374
M=/home/alexis/.t3/worktrees/tertius/ab-374-main
N=/home/alexis/.t3/worktrees/tertius/ab-374-noupdate
S=/tmp/claude-1000/-home-alexis--t3-worktrees-tertius-t3-b487272c-54fa5c703e905725/b5e1aa6e-f642-4517-8616-165c694fa4b1/scratchpad
Q=$(( $(nproc) / 4 ))
(cd $N && DOTNET_PROCESSOR_COUNT=$Q nice -n 10 bash tools/demo-publish.sh $S/pub374-noupdate.log) || { echo "publish failed"; exit 1; }
echo published
until awk '{ exit !($1 < 6) }' /proc/loadavg; do sleep 60; done
echo "load $(cut -d' ' -f1-3 /proc/loadavg)"
export DEMO_ARGS='--size 1920x1080 --video none --step-timestamps on' AB_SKIP_BUILD=1
cd $W
rm -rf $S/ab374-surface2 $S/ab374-deck2
bash tools/ab-timing/ab_run.sh $S/ab374-surface2 $S/time-surface.json 5 main=$M branch=$W noupdate=$N; echo "surface rc $?"
until awk '{ exit !($1 < 6) }' /proc/loadavg; do sleep 60; done
echo "load $(cut -d' ' -f1-3 /proc/loadavg)"
bash tools/ab-timing/ab_run.sh $S/ab374-deck2 $S/time-deck.json 5 main=$M branch=$W; echo "deck rc $?"
