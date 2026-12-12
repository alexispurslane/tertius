#!/usr/bin/env bash
# r2.sh: round 2's GPU takes, in the dev shell: panel edges, grain walks, then the doorway dumps per kind and frame.
set -u
P=/tmp/claude-1000/-home-alexis--t3-worktrees-tertius-t3-79bae27f-e9dde9ea07f5a464/5369ec58-fe9a-43ba-b4b7-9915865e9603/scratchpad
S=$P/r281; T=/home/alexis/.t3/worktrees/tertius/research-281-edge-widths; O=$S/out2; PT=$P/pt268
BIN=tests/Tertius.Rendering.Tests/bin/Checked/net11.0/Tertius.Rendering.Tests
cd $T
for m in ThePanelsReflectedEdge TheWalksGrainOffTheEdges; do
  TERTIUS_R281_OUT=$O bash tools/gpu-lock.sh --shared $O/$m.lock.log $BIN -method "Tertius.Rendering.Tests.ReflectionEdgeWidthProbes.$m" -parallel none > $O/$m.log 2>&1
  echo "$m $? $(date +%T)" >> $O/status
done
for kind in current split probe-rays; do for f in 48 52 56 100; do
  scene=0; [ $kind = current ] && [ $f != 100 ] && scene=1
  P281_KIND=$kind P268_SCENE=$scene bash $PT/dump.sh $T $O/dump/$kind/f$f 64,97,128 $f 64
  echo "dump $kind $f $(tail -1 $O/dump/$kind/f$f/run.log) $(date +%T)" >> $O/status
done; done
echo done >> $O/status
