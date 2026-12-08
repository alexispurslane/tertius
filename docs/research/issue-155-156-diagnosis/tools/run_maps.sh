#!/usr/bin/env bash
# run_maps.sh <tree> <outdir> <shader> [scenes...]: per scene, the still, the diag probe's floats and (with MESH=1) the mesh dump.
S=/tmp/claude-1000/-home-alexis--t3-worktrees-tertius-t3-43894531-e8a7d0ad07245e2f/c2cc4b7b-9d4d-4122-b3cb-661a55c272d4/scratchpad
T=$1; O=$2; SH=$3; shift 3
LOCK=/home/alexis/Development/tertius/tools/gpu-lock.sh
mkdir -p $O
declare -A JS=( [cabin]=$S/stills/still-cabin.json [cockpit]=$S/stills/still-cockpit.json [seat]=$S/stills/still-seat.json [deck]=$S/stills/still-deck.json )
declare -A EX=( [cabin]=0.08042908 [cockpit]=2.7285461 [seat]=-0.03996277 [deck]=-3.0201416 )
declare -A FR=( [cabin]=still-000059 [cockpit]=still-000059 [seat]=cabin-4 [deck]=still-000059 )
export TERTIUS_CONTENT_ROOT=/home/alexis/Development/tertius/content
cd $T
for n in "$@"; do
  rm -rf $O/$n; mkdir -p $O/$n
  env TERTIUS_DIAG_PROBE=$O/$n.bin TERTIUS_DIAG_SHADER=$SH ${MESH:+TERTIUS_DIAG_MESH=$O/$n-mesh} bash $LOCK --shared $O/lock.log src/Tertius.Demo/bin/Release/net11.0/Tertius.Demo --script ${JS[$n]} --headless --out $O/$n --exposure ${EX[$n]} > $O/$n.log 2>&1
  echo "$n exit $?" >> $O/summary.txt
  cp $O/$n/${FR[$n]}.png $O/$n.png 2>/dev/null; cp $O/$n/exposure.json $O/$n-exposure.json 2>/dev/null
  find $O/$n -name '*.png' -delete
done
echo done > $O/exit
