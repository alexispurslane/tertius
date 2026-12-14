#!/usr/bin/env bash
cd /home/alexis/.t3/worktrees/tertius/t3-c4aa169e-ef1f2bc7d2ef2d55
for sc in orbit exit; do
  nice -n 10 taskset -c 0-7 nix develop --command python3 -I /tmp/claude-1000/-home-alexis--t3-worktrees-tertius-t3-c4aa169e-ef1f2bc7d2ef2d55/fa160dc8-4148-4972-ae59-b6355a7a926c/scratchpad/r383/designs.py /tmp/claude-1000/-home-alexis--t3-worktrees-tertius-t3-c4aa169e-ef1f2bc7d2ef2d55/fa160dc8-4148-4972-ae59-b6355a7a926c/scratchpad/r383/ptb/pt /tmp/claude-1000/-home-alexis--t3-worktrees-tertius-t3-c4aa169e-ef1f2bc7d2ef2d55/fa160dc8-4148-4972-ae59-b6355a7a926c/scratchpad/r383/dump-$sc/renderer-0/frame-0 /tmp/claude-1000/-home-alexis--t3-worktrees-tertius-t3-c4aa169e-ef1f2bc7d2ef2d55/fa160dc8-4148-4972-ae59-b6355a7a926c/scratchpad/r383/out-$sc 3 64 > /tmp/claude-1000/-home-alexis--t3-worktrees-tertius-t3-c4aa169e-ef1f2bc7d2ef2d55/fa160dc8-4148-4972-ae59-b6355a7a926c/scratchpad/r383/designs-$sc.log 2>&1
  echo $? > /tmp/claude-1000/-home-alexis--t3-worktrees-tertius-t3-c4aa169e-ef1f2bc7d2ef2d55/fa160dc8-4148-4972-ae59-b6355a7a926c/scratchpad/r383/designs-$sc.exit
done
