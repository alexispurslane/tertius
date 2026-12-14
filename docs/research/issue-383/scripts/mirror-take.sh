#!/usr/bin/env bash
# usage: mirror-take.sh <tree> <label>: the orbit and exit mirror takes of a research tree, with frame dumps.
tree=$1; label=$2; out=/tmp/claude-1000/-home-alexis--t3-worktrees-tertius-t3-c4aa169e-ef1f2bc7d2ef2d55/fa160dc8-4148-4972-ae59-b6355a7a926c/scratchpad/r383/mt-$label
rm -rf $out; mkdir -p $out
cd $tree
export TERTIUS_CONTENT_ROOT=/home/alexis/Development/tertius/content
D=src/Tertius.Demo/bin/Release/net11.0/Tertius.Demo
TERTIUS_R261_CLEAR=1 TERTIUS_R261_VIEW='10.319999,-1.850000,12.000000;-0.15304591,0.69034548,0.15304588,0.69034559' \
  TERTIUS_SCENE_DUMP=0,1:$out/dump-orbit $D --script /tmp/claude-1000/-home-alexis--t3-worktrees-tertius-t3-c4aa169e-ef1f2bc7d2ef2d55/fa160dc8-4148-4972-ae59-b6355a7a926c/scratchpad/r383/orbit-mirror.json --headless --out $out/take-orbit --size 1920x1080 --upscaling off > $out/orbit.log 2>&1
echo "orbit $?"
TERTIUS_R261_VIEW='1.034927,1.379744,-11.935129;0.51871338,-0.82485395,-0.02779330,0.22311416' \
  TERTIUS_SCENE_DUMP=0,1:$out/dump-exit $D --script /tmp/claude-1000/-home-alexis--t3-worktrees-tertius-t3-c4aa169e-ef1f2bc7d2ef2d55/fa160dc8-4148-4972-ae59-b6355a7a926c/scratchpad/r383/exit-mirror.json --headless --out $out/take-exit --size 1920x1080 --upscaling off > $out/exit.log 2>&1
echo "exit $?"
