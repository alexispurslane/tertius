#!/usr/bin/env bash
# maps.sh <tree> <tag>: build the tree's demo, then the blind maps and frames of the cabin still, the seat still and walk frame 163.
S=/tmp/claude-1000/-home-alexis--t3-worktrees-tertius-t3-94b07612-22233faf52bdeb46/122c4d11-f381-4ec7-8c7a-c6d30c26dc5f/scratchpad
T=$1; G=$2
(cd $T && dotnet build src/Tertius.Demo -c Release -nologo -v:q -p:RunAnalyzers=false -p:TreatWarningsAsErrors=false > $S/ds/$G-build.log 2>&1) || { echo "build $G failed"; exit 1; }
bash $S/run.sh $T $S/ds/$G-cabin $S/stills/still-cabin.json still-000059 0.18412781 screen_trace_volmap.comp; echo "cabin $?"
bash $S/run.sh $T $S/ds/$G-seat $S/stills/still-seat.json cabin-4 -0.049209595 screen_trace_volmap.comp; echo "seat $?"
bash $S/run.sh $T $S/ds/$G-walk $S/walk163.json cockpit-000163 3.6403224 screen_trace_volmap.comp; echo "walk $?"
rm -rf $S/ds/$G-*.d
