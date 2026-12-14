#!/usr/bin/env bash
# Option E of #374 is main's design (one bottom level per mesh). Times main 58c90147a against main with a rebase forced
# every second frame, on demo-surface.
M=/home/alexis/.t3/worktrees/tertius/ab-374-main
F=/home/alexis/.t3/worktrees/tertius/ab-374-force
S=/tmp/claude-1000/-home-alexis--t3-worktrees-tertius-t3-b487272c-54fa5c703e905725/b5e1aa6e-f642-4517-8616-165c694fa4b1/scratchpad
Q=$(( $(nproc) / 4 ))
for t in $M $F; do
  (cd $t && DOTNET_PROCESSOR_COUNT=$Q nice -n 10 bash tools/demo-publish.sh $S/pub374e-$(basename $t).log) || { echo "publish $t failed"; exit 1; }
done
echo published
until awk '{ exit !($1 < 6) }' /proc/loadavg; do sleep 60; done
echo "load $(cut -d' ' -f1-3 /proc/loadavg)"
export DEMO_ARGS='--size 1920x1080 --video none --step-timestamps on' AB_SKIP_BUILD=1
cd $M
rm -rf $S/ab374-e
bash tools/ab-timing/ab_run.sh $S/ab374-e $S/time-surface.json 5 main=$M force=$F; echo "surface rc $?"
