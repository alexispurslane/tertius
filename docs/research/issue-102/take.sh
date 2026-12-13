#!/usr/bin/env bash
# take.sh <outdir> <seed> [extra args...]: one headless take of board.json under the shared GPU lock.
set -u
out=$1; seed=$2; shift 2
cd /home/alexis/.t3/worktrees/tertius/research-102-crossing
mkdir -p "$out"
TERTIUS_NOISE_SEED=$seed bash tools/gpu-lock.sh --shared "$out/lock.log" \
  dotnet run --no-build -c Release --project src/Tertius.Demo -- --script captures/i102/board.json --headless --out "$out" "$@" > "$out/run.log" 2>&1
echo $? > "$out/exit"
