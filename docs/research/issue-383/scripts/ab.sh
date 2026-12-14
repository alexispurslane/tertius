#!/usr/bin/env bash
cd /home/alexis/.t3/worktrees/tertius/t3-c4aa169e-ef1f2bc7d2ef2d55
for sc in deck:scripts/temporal-upscale-timing.json orbit:/tmp/claude-1000/-home-alexis--t3-worktrees-tertius-t3-c4aa169e-ef1f2bc7d2ef2d55/fa160dc8-4148-4972-ae59-b6355a7a926c/scratchpad/r383/orbit-pane-timing.json; do
  n=${sc%%:*}; f=${sc#*:}
  DEMO_ARGS='--size 1920x1080 --video none --step-timestamps on' TERTIUS_CONTENT_ROOT=/home/alexis/Development/tertius/content     bash tools/ab-timing/ab_run.sh /tmp/claude-1000/-home-alexis--t3-worktrees-tertius-t3-c4aa169e-ef1f2bc7d2ef2d55/fa160dc8-4148-4972-ae59-b6355a7a926c/scratchpad/r383/ab-$n $f 5 main=/tmp/claude-1000/-home-alexis--t3-worktrees-tertius-t3-c4aa169e-ef1f2bc7d2ef2d55/fa160dc8-4148-4972-ae59-b6355a7a926c/scratchpad/r383/tree-vmain branch=/home/alexis/.t3/worktrees/tertius/t3-c4aa169e-ef1f2bc7d2ef2d55 > /tmp/claude-1000/-home-alexis--t3-worktrees-tertius-t3-c4aa169e-ef1f2bc7d2ef2d55/fa160dc8-4148-4972-ae59-b6355a7a926c/scratchpad/r383/ab-$n.log 2>&1
  echo "$n $?"
  python3 -I tools/ab-timing/ab_report.py /tmp/claude-1000/-home-alexis--t3-worktrees-tertius-t3-c4aa169e-ef1f2bc7d2ef2d55/fa160dc8-4148-4972-ae59-b6355a7a926c/scratchpad/r383/ab-$n --base main > /tmp/claude-1000/-home-alexis--t3-worktrees-tertius-t3-c4aa169e-ef1f2bc7d2ef2d55/fa160dc8-4148-4972-ae59-b6355a7a926c/scratchpad/r383/ab-$n-report.txt 2>&1
done
echo done > /tmp/claude-1000/-home-alexis--t3-worktrees-tertius-t3-c4aa169e-ef1f2bc7d2ef2d55/fa160dc8-4148-4972-ae59-b6355a7a926c/scratchpad/r383/ab.exit
