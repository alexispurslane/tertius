#!/usr/bin/env bash
# usage: walk-take.sh <tree> <label> <scene: orbit|exit> [size]: a walk film of a clean tree, as a video, with its log.
tree=$1; label=$2; scene=$3; size=${4:-1920x1080}
S=/tmp/claude-1000/-home-alexis--t3-worktrees-tertius-t3-c4aa169e-ef1f2bc7d2ef2d55/fa160dc8-4148-4972-ae59-b6355a7a926c/scratchpad/r383
out=$S/wk-$label-$scene; rm -rf $out; mkdir -p $out
cd $tree
export TERTIUS_CONTENT_ROOT=/home/alexis/Development/tertius/content
src/Tertius.Demo/bin/Release/net11.0/Tertius.Demo --script $S/walk-$scene.json --headless --out $out --size $size --video $out/walk.mkv > $out/run.log 2>&1
echo "$label $scene $?"
