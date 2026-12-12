#!/usr/bin/env bash
# ab_env.sh <out> <runs>: interleaved deck timings of one tree under env-var variants (ab_run.sh's loop, one tree).
# Run inside nix develop, under the exclusive GPU lock.
set -euo pipefail
out=$1; runs=$2
cd /home/alexis/.t3/worktrees/tertius/research-281-edge-widths
source tools/demo-publish.sh
script=scripts/temporal-upscale-timing.json
args="--size 1920x1080 --video none --step-timestamps on --exposure -0.04"
names=(current A B Bnear)
envs=("" "TERTIUS_TRACE_MAX_ROUGHNESS=0.5" "TERTIUS_TRACE_MAX_ROUGHNESS=0.5 TERTIUS_LOBE_SPLIT=1" "TERTIUS_TRACE_MAX_ROUGHNESS=0.5 TERTIUS_LOBE_SPLIT=3")
mkdir -p $out/out
echo "warming up"
"$demo_binary" --script $script --headless --out $out/out/warm-up $args > $out/out/warm-up.log 2>&1; rm -rf $out/out/warm-up
for ((round=1; round<=runs; round++)); do
  order=(0 1 2 3); (( round % 2 == 0 )) && order=(3 2 1 0)
  for i in "${order[@]}"; do
    n=${names[i]}; mkdir -p $out/out/$n
    env ${envs[i]} "$demo_binary" --script $script --headless --out $out/out/$n/run-$round $args > $out/out/$n/run-$round.log 2>&1
    echo "$n run $round: $(grep -h 'GPU frame span' $out/out/$n/run-$round.log || echo none)"
  done
done
