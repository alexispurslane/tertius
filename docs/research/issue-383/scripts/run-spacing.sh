#!/usr/bin/env bash
cd /home/alexis/.t3/worktrees/tertius/t3-c4aa169e-ef1f2bc7d2ef2d55
export R383_VARIANTS=spacing
go() { # scene back step pane
  local f=/tmp/claude-1000/-home-alexis--t3-worktrees-tertius-t3-c4aa169e-ef1f2bc7d2ef2d55/fa160dc8-4148-4972-ae59-b6355a7a926c/scratchpad/r383/dump-$1/renderer-0/frame-0
  if [ "$2" != 0 ]; then nice -n 10 nix develop --command python3 -I /tmp/claude-1000/-home-alexis--t3-worktrees-tertius-t3-c4aa169e-ef1f2bc7d2ef2d55/fa160dc8-4148-4972-ae59-b6355a7a926c/scratchpad/r383/shift_dump.py $f /tmp/claude-1000/-home-alexis--t3-worktrees-tertius-t3-c4aa169e-ef1f2bc7d2ef2d55/fa160dc8-4148-4972-ae59-b6355a7a926c/scratchpad/r383/shift-$1-$2 $2 > /tmp/claude-1000/-home-alexis--t3-worktrees-tertius-t3-c4aa169e-ef1f2bc7d2ef2d55/fa160dc8-4148-4972-ae59-b6355a7a926c/scratchpad/r383/shift-$1-$2.log 2>&1; f=/tmp/claude-1000/-home-alexis--t3-worktrees-tertius-t3-c4aa169e-ef1f2bc7d2ef2d55/fa160dc8-4148-4972-ae59-b6355a7a926c/scratchpad/r383/shift-$1-$2; fi
  nice -n 10 taskset -c 0-7 nix develop --command python3 -I /tmp/claude-1000/-home-alexis--t3-worktrees-tertius-t3-c4aa169e-ef1f2bc7d2ef2d55/fa160dc8-4148-4972-ae59-b6355a7a926c/scratchpad/r383/designs.py /tmp/claude-1000/-home-alexis--t3-worktrees-tertius-t3-c4aa169e-ef1f2bc7d2ef2d55/fa160dc8-4148-4972-ae59-b6355a7a926c/scratchpad/r383/ptb/pt $f /tmp/claude-1000/-home-alexis--t3-worktrees-tertius-t3-c4aa169e-ef1f2bc7d2ef2d55/fa160dc8-4148-4972-ae59-b6355a7a926c/scratchpad/r383/sp-$1-$2 $3 64 $4 > /tmp/claude-1000/-home-alexis--t3-worktrees-tertius-t3-c4aa169e-ef1f2bc7d2ef2d55/fa160dc8-4148-4972-ae59-b6355a7a926c/scratchpad/r383/spacing-$1-$2.log 2>&1
}
go exit 0 3 228; go exit 0.4 2 228; go orbit 0.6 4 23; go orbit 1.5 3 23
echo done > /tmp/claude-1000/-home-alexis--t3-worktrees-tertius-t3-c4aa169e-ef1f2bc7d2ef2d55/fa160dc8-4148-4972-ae59-b6355a7a926c/scratchpad/r383/spacing.exit
