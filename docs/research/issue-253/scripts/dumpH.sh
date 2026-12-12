#!/usr/bin/env bash
# dumpH.sh <name> <tree> <roughness> <max trace roughness> [scene]: boarding dumps of frames 70 to 81 and 120 to 131 with the two
# probe views, the ground (every material of the usual roughness) at <roughness>, into /tmp/claude-1000/-home-alexis--t3-worktrees-tertius-t3-eff86720-ca298ed8d3cea4f2/b1e1390a-9a11-48b1-a434-956459dd91af/scratchpad/h253/d/<name>. With "scene", the
# full take also dumps the triangles and lights for the trace.
n=$1; t=$2; export TERTIUS_RESEARCH_ROUGHNESS=$3 TERTIUS_MAX_TRACE_ROUGHNESS=$4; sc=$5
export REPO=/home/alexis/.t3/worktrees/tertius/issue-253
export TERTIUS_DUMP_RAW_FRAMES=70,71,72,73,74,75,76,77,78,79,80,81,120,121,122,123,124,125,126,127,128,129,130,131
B=/home/alexis/.t3/worktrees/tertius/issue-253/docs/research/issue-237/boarding.json
D=/tmp/claude-1000/-home-alexis--t3-worktrees-tertius-t3-eff86720-ca298ed8d3cea4f2/b1e1390a-9a11-48b1-a434-956459dd91af/scratchpad/h253/d/$n; V=/tmp/claude-1000/-home-alexis--t3-worktrees-tertius-t3-eff86720-ca298ed8d3cea4f2/b1e1390a-9a11-48b1-a434-956459dd91af/scratchpad/h253/v; mkdir -p $V; rm -rf -- "${D:?}"
(cd $t && dotnet build src/Tertius.Demo -c Release -v quiet -nologo > $V/$n-build.log 2>&1) || { echo "build fail" > $V/$n.done; exit 1; }
(TERTIUS_DUMP_SCENE=$([ "$sc" = scene ] && echo 1 || echo 0) TERTIUS_DUMP_VOLUME=$D/full bash /tmp/claude-1000/-home-alexis--t3-worktrees-tertius-t3-eff86720-ca298ed8d3cea4f2/b1e1390a-9a11-48b1-a434-956459dd91af/scratchpad/h247/take3.sh $t $B $V/$n-full --exposure -5.043 > $V/$n-full.log 2>&1) &
(TERTIUS_PROBE_VIEW=1 TERTIUS_DUMP_VOLUME=$D/view1 bash /tmp/claude-1000/-home-alexis--t3-worktrees-tertius-t3-eff86720-ca298ed8d3cea4f2/b1e1390a-9a11-48b1-a434-956459dd91af/scratchpad/h247/take3.sh $t $B $V/$n-view1 --exposure -5.043 > $V/$n-view1.log 2>&1) &
(TERTIUS_PROBE_VIEW=2 TERTIUS_DUMP_VOLUME=$D/view2 bash /tmp/claude-1000/-home-alexis--t3-worktrees-tertius-t3-eff86720-ca298ed8d3cea4f2/b1e1390a-9a11-48b1-a434-956459dd91af/scratchpad/h247/take3.sh $t $B $V/$n-view2 --exposure -5.043 > $V/$n-view2.log 2>&1) &
wait
echo done > $V/$n.done
